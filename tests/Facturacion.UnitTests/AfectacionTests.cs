using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class AfectacionTests
{
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Sac = GeneradorXmlBaja.Sac;
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static readonly Producto Tijeras = Producto.Crear("P1", "Tijeras", "NIU", 50m);
    private static readonly Producto Libro = Producto.Crear("LIB", "Libro", "NIU", 45m, afectacion: Afectacion.Exonerado);
    private static readonly Producto Taller = Producto.Crear("EDU", "Taller", "ZZ", 120m, afectacion: Afectacion.Inafecto);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);

    /// <summary>F001-1: 1 tijeras (S/ 59), 2 libros exonerados (S/ 90) y 1 taller inafecto (S/ 120).</summary>
    private static Comprobante Mixta() =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Tijeras, 1m), (Libro, 2m), (Taller, 1m)]);

    [Fact]
    public void Solo_lo_gravado_lleva_igv_y_los_totales_se_separan_por_afectacion()
    {
        Assert.Equal(45m, Libro.PrecioUnitario);
        Assert.Equal(59m, Tijeras.PrecioUnitario);

        var f = Mixta();

        Assert.Equal(50m, f.TotalGravado);
        Assert.Equal(90m, f.TotalExonerado);
        Assert.Equal(120m, f.TotalInafecto);
        Assert.Equal(9m, f.TotalIgv);
        Assert.Equal(269m, f.Total);
        Assert.Equal([Afectacion.Gravado, Afectacion.Exonerado, Afectacion.Inafecto], f.Lineas.Select(l => l.Afectacion));
        Assert.All(f.Lineas.Skip(1), l => Assert.Equal(0m, l.Igv));
    }

    [Fact]
    public void El_xml_lleva_un_subtotal_por_tributo_y_el_codigo_de_afectacion_por_linea()
    {
        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(Mixta(), Emisor)).Root!;

        var subtotales = raiz.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal")
            .ToDictionary(
                s => s.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "ID")!.Value,
                s => s.Element(Cbc + "TaxableAmount")!.Value);
        Assert.Equal(new Dictionary<string, string> { ["1000"] = "50.00", ["9997"] = "90.00", ["9998"] = "120.00" }, subtotales);
        Assert.Equal("260.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("269.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);

        var codigos = raiz.Elements(Cac + "InvoiceLine")
            .Select(l => l.Descendants(Cbc + "TaxExemptionReasonCode").Single().Value).ToList();
        Assert.Equal(["10", "20", "30"], codigos);
        var exonerado = raiz.Elements(Cac + "InvoiceLine").ElementAt(1);
        Assert.Equal("EXO", exonerado.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "Name")!.Value);
    }

    [Fact]
    public void Una_factura_solo_exonerada_no_lleva_subtotal_de_igv()
    {
        var f = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Libro, 1m)]);

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(f, Emisor)).Root!;

        var esquemas = raiz.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal")
            .Select(s => s.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "ID")!.Value).ToList();
        Assert.Equal(["9997"], esquemas);
        Assert.Equal("0.00", raiz.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
    }

    [Fact]
    public void La_devolucion_de_una_linea_exonerada_no_acredita_igv()
    {
        var f = Mixta();
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);

        var n = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [], MotivoNotaCredito.DevolucionPorItem, "Devolvió un libro", Hoy, [(2, 1m)]);

        var l = Assert.Single(n.Lineas);
        Assert.Equal(Afectacion.Exonerado, l.Afectacion);
        Assert.Equal(0m, l.Igv);
        Assert.Equal(45m, n.TotalExonerado);
        Assert.Equal(45m, n.Total);
    }

    [Fact]
    public void El_resumen_diario_separa_los_importes_por_tipo_de_operacion()
    {
        var b = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE", null), Hoy, [(Tijeras, 1m), (Libro, 1m)]);
        b.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        var baja = ComunicacionBaja.Crear(b, [], "Error", Hoy, 1);

        var raiz = XDocument.Parse(new GeneradorXmlBaja().Generar(baja, b, Emisor)).Root!;

        var pagos = raiz.Descendants(Sac + "BillingPayment")
            .ToDictionary(p => p.Element(Cbc + "InstructionID")!.Value, p => p.Element(Cbc + "PaidAmount")!.Value);
        Assert.Equal(new Dictionary<string, string> { ["01"] = "50.00", ["02"] = "45.00" }, pagos);
    }

    [Fact]
    public void Un_concepto_de_nota_de_debito_puede_ser_exonerado()
    {
        var f = Mixta();
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);

        var n = Comprobante.EmitirNotaDebito(Serie.Crear(TipoComprobante.NotaDebito, "FD01"), f,
            MotivoNotaDebito.AumentoValor, "Mayor valor del libro", Hoy, [("Mayor valor", 1m, 5m, Afectacion.Exonerado)]);

        Assert.Equal(5m, n.TotalExonerado);
        Assert.Equal(5m, n.Total);
        Assert.Equal(5m, n.Lineas[0].PrecioUnitario);
    }
}
