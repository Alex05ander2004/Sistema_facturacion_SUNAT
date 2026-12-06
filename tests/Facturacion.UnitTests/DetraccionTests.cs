using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class DetraccionTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private const string Cuenta = "00-000-123456";

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    // S/ 100.00 con IGV por hora.
    private static readonly Producto Servicio = Producto.Crear("SRV", "Servicio de catering por hora", "ZZ", 84.7458m);
    private static readonly Producto Licencia = Producto.Crear("LIC", "Licencia anual", "ZZ", 1000m, "USD");
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);
    private static readonly Cliente ConDni = Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE DE PRUEBA", null);

    private static Comprobante Factura(decimal horas) =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Servicio, horas)]);

    [Fact]
    public void Una_factura_de_mas_de_700_soles_guarda_servicio_porcentaje_monto_y_cuenta()
    {
        var f = Factura(8m);

        f.SujetarADetraccion("037", Cuenta);

        Assert.True(f.SujetoADetraccion);
        Assert.Equal(800.00m, f.Total);
        Assert.Equal("037", f.DetraccionCodigo);
        Assert.Equal(12m, f.DetraccionPorcentaje);
        Assert.Equal(96.00m, f.DetraccionMonto);
        Assert.Equal(Cuenta, f.DetraccionCuenta);
    }

    [Fact]
    public void El_porcentaje_depende_del_servicio()
    {
        var f = Factura(8m);

        f.SujetarADetraccion("030", Cuenta);

        Assert.Equal(4m, f.DetraccionPorcentaje);
        Assert.Equal(32.00m, f.DetraccionMonto);
    }

    [Fact]
    public void Solo_aplica_a_facturas_en_soles_de_mas_de_700_con_cuenta_y_servicio_conocido()
    {
        Assert.Contains("más de S/ 700.00", Assert.Throws<DomainException>(() => Factura(7m).SujetarADetraccion("037", Cuenta)).Message);
        Assert.Contains("cuenta de detracciones",
            Assert.Throws<DomainException>(() => Factura(8m).SujetarADetraccion("037", null)).Message);
        Assert.Contains("999", Assert.Throws<DomainException>(() => Factura(8m).SujetarADetraccion("999", Cuenta)).Message);
        Assert.Throws<DomainException>(() => Factura(8m).SujetarADetraccion("037", "cuenta del BN"));

        var boleta = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"), ConDni, Hoy, [(Servicio, 8m)]);
        Assert.Contains("facturas", Assert.Throws<DomainException>(() => boleta.SujetarADetraccion("037", Cuenta)).Message);

        var enDolares = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Licencia, 1m)]);
        Assert.Contains("tipo de cambio", Assert.Throws<DomainException>(() => enDolares.SujetarADetraccion("037", Cuenta)).Message);
    }

    [Fact]
    public void El_xml_lleva_tipo_de_operacion_leyenda_cuenta_y_monto_en_soles()
    {
        var f = Factura(8m);
        f.SujetarADetraccion("037", Cuenta);

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(f, Emisor)).Root!;

        Assert.Equal("1001", raiz.Element(Cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);
        var leyenda = raiz.Elements(Cbc + "Note").Single(n => n.Attribute("languageLocaleID")?.Value == "2006");
        Assert.Equal("Operación sujeta a detracción", leyenda.Value);

        var medio = raiz.Element(Cac + "PaymentMeans")!;
        Assert.Equal("Detraccion", medio.Element(Cbc + "ID")!.Value);
        Assert.Equal("001", medio.Element(Cbc + "PaymentMeansCode")!.Value);
        Assert.Equal(Cuenta, medio.Element(Cac + "PayeeFinancialAccount")!.Element(Cbc + "ID")!.Value);

        var condiciones = raiz.Elements(Cac + "PaymentTerms").ToList();
        Assert.Equal(["Detraccion", "FormaPago"], condiciones.Select(t => t.Element(Cbc + "ID")!.Value));
        var detraccion = condiciones[0];
        Assert.Equal("037", detraccion.Element(Cbc + "PaymentMeansID")!.Value);
        Assert.Equal("12.00", detraccion.Element(Cbc + "PaymentPercent")!.Value);
        Assert.Equal("96.00", detraccion.Element(Cbc + "Amount")!.Value);
        Assert.Equal("PEN", detraccion.Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);

        // UBL: los medios de pago van antes que las condiciones de pago, y ambos antes de los impuestos.
        var orden = raiz.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.True(orden.IndexOf("PaymentMeans") < orden.IndexOf("PaymentTerms"));
        Assert.True(orden.LastIndexOf("PaymentTerms") < orden.IndexOf("TaxTotal"));
    }

    [Fact]
    public void Sin_detraccion_el_xml_queda_como_venta_interna()
    {
        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(Factura(8m), Emisor)).Root!;

        Assert.Equal("0101", raiz.Element(Cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);
        Assert.Null(raiz.Element(Cac + "PaymentMeans"));
        Assert.Single(raiz.Elements(Cbc + "Note"));
    }

    [Fact]
    public void La_cuenta_de_la_empresa_se_valida_y_se_puede_quitar()
    {
        var emisor = new Emisor
        {
            Ruc = "20000000001", RazonSocial = "X", NombreComercial = "X", Ubigeo = "040101",
            Departamento = "A", Provincia = "A", Distrito = "A", Direccion = "A",
        };

        emisor.CambiarCuentaDetracciones(" 00-000-123456 ");
        Assert.Equal(Cuenta, emisor.CuentaDetracciones);
        Assert.Throws<DomainException>(() => emisor.CambiarCuentaDetracciones("123"));
        emisor.CambiarCuentaDetracciones("");
        Assert.Null(emisor.CuentaDetracciones);
    }

    [Fact]
    public void El_pdf_con_detraccion_se_genera()
    {
        var f = Factura(8m);
        f.SujetarADetraccion("037", Cuenta);
        f.RegistrarFirma("<Invoice/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        var pdf = new GeneradorPdf().Generar(f, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
