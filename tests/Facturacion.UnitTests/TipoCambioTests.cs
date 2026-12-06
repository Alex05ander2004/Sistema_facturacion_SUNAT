using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class TipoCambioTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private const decimal Tc = 3.478m;

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    // US$ 100.00 con IGV.
    private static readonly Producto Licencia = Producto.Crear("LIC", "Licencia anual", "ZZ", 84.7458m, Monedas.Dolares);
    private static readonly Producto Cafe = Producto.Crear("CAF", "Café", "NIU", 10m);
    private static readonly Cliente SinDocumento = Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "-", "CLIENTES VARIOS", null);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);

    private static Comprobante Boleta(decimal licencias, decimal? tc = Tc) =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"), SinDocumento, Hoy, [(Licencia, licencias)], tc);

    private static Comprobante Factura(decimal licencias, decimal? tc = Tc) =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Licencia, licencias)], tc);

    [Fact]
    public void Lee_el_archivo_que_publica_sunat()
    {
        var tipo = TipoCambio.DesdeSunat("06/12/2026|3.474|3.478|\n")!;

        Assert.Equal(new DateOnly(2026, 12, 6), tipo.Fecha);
        Assert.Equal(3.474m, tipo.Compra);
        Assert.Equal(3.478m, tipo.Venta);
        Assert.Equal(OrigenTipoCambio.Sunat, tipo.Origen);

        Assert.Null(TipoCambio.DesdeSunat("<html>error</html>"));
        Assert.Null(TipoCambio.DesdeSunat("06/12/2026|0|3.478|"));
        Assert.Null(TipoCambio.DesdeSunat(""));
    }

    [Fact]
    public void Valida_los_valores_registrados_a_mano()
    {
        Assert.Contains("tres decimales", Assert.Throws<DomainException>(() =>
            TipoCambio.Crear(Hoy, 3.4741m, 3.478m, OrigenTipoCambio.Manual)).Message);
        Assert.Contains("mayor que el de venta", Assert.Throws<DomainException>(() =>
            TipoCambio.Crear(Hoy, 3.5m, 3.478m, OrigenTipoCambio.Manual)).Message);
        Assert.Throws<DomainException>(() => TipoCambio.Crear(Hoy, 0m, 3.478m, OrigenTipoCambio.Manual));
    }

    [Fact]
    public void Un_comprobante_en_dolares_guarda_el_tipo_de_cambio_y_uno_en_soles_no()
    {
        Assert.Equal(Tc, Factura(1m).TipoCambio);
        Assert.Equal(347.80m, Factura(1m).EnSoles(100m));

        var enSoles = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Cafe, 1m)], Tc);
        Assert.Null(enSoles.TipoCambio);
        Assert.Equal(11.80m, enSoles.EnSoles(11.80m));
    }

    [Fact]
    public void Una_boleta_en_dolares_sin_documento_se_compara_en_soles_con_el_limite()
    {
        // US$ 200.00 son S/ 695.60: no llega a S/ 700.
        Assert.Equal(200m, Boleta(2m).Total);

        // US$ 300.00 son S/ 1,043.40.
        var error = Assert.Throws<DomainException>(() => Boleta(3m));
        Assert.Contains("al tipo de cambio 3.478 son S/ 1,043.40", error.Message);

        Assert.Contains("no hay tipo de cambio", Assert.Throws<DomainException>(() => Boleta(1m, tc: null)).Message);
    }

    [Fact]
    public void La_detraccion_en_dolares_se_calcula_en_soles_y_las_cuotas_la_descuentan_en_dolares()
    {
        var f = Factura(3m); // US$ 300.00 = S/ 1,043.40

        f.SujetarADetraccion("037", "00-000-123456");

        Assert.Equal(125.21m, f.DetraccionMonto); // 12 % de S/ 1,043.40, en soles
        Assert.Equal(36.00m, f.DetraccionEnMoneda); // S/ 125.21 / 3.478
        Assert.Equal(264.00m, f.MontoPendiente);

        f.VenderAlCredito([(264m, Hoy.AddDays(30))]);
        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(f, Emisor)).Root!;
        var condiciones = raiz.Elements(Cac + "PaymentTerms").ToList();
        Assert.Equal("125.21", condiciones[0].Element(Cbc + "Amount")!.Value);
        Assert.Equal("PEN", condiciones[0].Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);
        Assert.Equal("264.00", condiciones[1].Element(Cbc + "Amount")!.Value);
        Assert.Equal("USD", condiciones[1].Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);
    }

    [Fact]
    public void La_detraccion_en_dolares_pide_tipo_de_cambio_y_pasar_de_700_soles()
    {
        // US$ 200.00 son S/ 695.60.
        Assert.Contains("son S/ 695.60", Assert.Throws<DomainException>(() =>
            Factura(2m).SujetarADetraccion("037", "00-000-123456")).Message);
        Assert.Contains("no hay tipo de cambio", Assert.Throws<DomainException>(() =>
            Factura(3m, tc: null).SujetarADetraccion("037", "00-000-123456")).Message);
    }

    [Fact]
    public void Las_notas_llevan_el_tipo_de_cambio_del_comprobante_que_modifican()
    {
        var f = Factura(1m);
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), DateTimeOffset.UtcNow);

        var nota = Comprobante.EmitirNotaCredito(Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [],
            MotivoNotaCredito.AnulacionOperacion, "Se anuló", Hoy.AddDays(3), []);

        Assert.Equal(Tc, nota.TipoCambio);
    }
}
