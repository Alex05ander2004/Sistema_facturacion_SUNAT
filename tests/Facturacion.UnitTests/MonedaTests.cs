using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class MonedaTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly DateOnly Hoy = new(2026, 12, 6);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static readonly Producto Licencia = Producto.Crear("LIC", "Licencia anual", "ZZ", 100m, "usd");
    private static readonly Producto Cafe = Producto.Crear("CAF", "Café", "NIU", 6.7797m);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);
    private static readonly Cliente SinDocumento = Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null);
    private static readonly Cliente ConDni = Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE DE PRUEBA", null);

    private static Comprobante FacturaEnDolares() =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Licencia, 1m)]);

    [Fact]
    public void El_producto_guarda_su_moneda_y_solo_acepta_soles_o_dolares()
    {
        Assert.Equal(Monedas.Dolares, Licencia.Moneda);
        Assert.Equal(Monedas.Soles, Cafe.Moneda);
        var ex = Assert.Throws<DomainException>(() => Producto.Crear("X", "Algo", "NIU", 1m, "EUR"));
        Assert.Contains("EUR", ex.Message);
    }

    [Fact]
    public void La_factura_toma_la_moneda_de_sus_productos_y_el_xml_la_lleva_en_todos_los_importes()
    {
        var f = FacturaEnDolares();

        Assert.Equal("USD", f.Moneda);
        Assert.Equal(118m, f.Total);
        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(f, Emisor)).Root!;
        Assert.Equal("USD", raiz.Element(Cbc + "DocumentCurrencyCode")!.Value);
        Assert.Equal("CIENTO DIECIOCHO CON 00/100 DÓLARES AMERICANOS", raiz.Element(Cbc + "Note")!.Value);
        var monedas = raiz.Descendants().Attributes("currencyID").Select(a => a.Value).Distinct().ToList();
        Assert.Equal(["USD"], monedas);
    }

    [Fact]
    public void No_se_mezclan_monedas_en_un_comprobante()
    {
        var ex = Assert.Throws<DomainException>(() =>
            Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Cafe, 1m), (Licencia, 1m)]));
        Assert.Contains("una sola moneda", ex.Message);
    }

    [Fact]
    public void Una_boleta_en_dolares_identifica_siempre_al_comprador()
    {
        var serie = Serie.Crear(TipoComprobante.Boleta, "B001");

        var ex = Assert.Throws<DomainException>(() => Comprobante.Emitir(serie, SinDocumento, Hoy, [(Licencia, 0.1m)]));
        Assert.Contains("DNI o RUC", ex.Message);
        Assert.Equal("USD", Comprobante.Emitir(serie, ConDni, Hoy, [(Licencia, 1m)]).Moneda);
    }

    [Fact]
    public void Las_notas_heredan_la_moneda_y_sus_mensajes_la_usan()
    {
        var f = FacturaEnDolares();
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");

        var nota = Comprobante.EmitirNotaCredito(serie, f, [], MotivoNotaCredito.DescuentoGlobal, "Pronto pago", Hoy, [], 10m);
        Assert.Equal("USD", nota.Moneda);

        var ex = Assert.Throws<DomainException>(() =>
            Comprobante.EmitirNotaCredito(serie, f, [], MotivoNotaCredito.DescuentoGlobal, "Pronto pago", Hoy, [], 118m));
        Assert.Contains("US$ 118.00", ex.Message);
    }

    [Fact]
    public void El_pdf_en_dolares_se_genera()
    {
        var f = FacturaEnDolares();
        f.RegistrarFirma("<Invoice/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        var pdf = new GeneradorPdf().Generar(f, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal("US$ 1,234.50", Montos.Formato(1234.5m, Monedas.Dolares));
    }
}
