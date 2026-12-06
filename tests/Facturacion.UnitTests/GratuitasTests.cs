using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class GratuitasTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Sac = GeneradorXmlBaja.Sac;
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    // S/ 59.00 con IGV.
    private static readonly Producto Tijeras = Producto.Crear("P1", "Tijeras", "NIU", 50m);
    // S/ 11.80 con IGV.
    private static readonly Producto Cinta = Producto.Crear("P2", "Cinta", "NIU", 10m);
    private static readonly Producto Libro = Producto.Crear("LIB", "Libro", "NIU", 45m, afectacion: Afectacion.Exonerado);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);

    /// <summary>Dos tijeras cobradas y una cinta de regalo.</summary>
    private static Comprobante ConBonificacion() =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy,
            [(Tijeras, 2m, false), (Cinta, 1m, true)]);

    private static XElement Xml(Comprobante c) => XDocument.Parse(new GeneradorXmlUbl().Generar(c, Emisor)).Root!;

    private static Comprobante Aceptado(Comprobante c)
    {
        c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return c;
    }

    [Fact]
    public void Lo_entregado_gratis_no_entra_en_el_total()
    {
        var f = ConBonificacion();

        Assert.Equal(100m, f.TotalGravado);
        Assert.Equal(18m, f.TotalIgv);
        Assert.Equal(118m, f.Total);
        Assert.Equal(10m, f.TotalGratuito);
        Assert.Equal(1.80m, f.IgvGratuito);
        Assert.False(f.EsGratuito);

        var cinta = f.Lineas[1];
        Assert.True(cinta.Gratuita);
        Assert.Equal("15", cinta.CodigoAfectacion);
        Assert.Equal(10m, cinta.ValorVenta);
        Assert.Equal(0m, cinta.Importe);
    }

    [Fact]
    public void El_codigo_de_la_bonificacion_depende_de_la_afectacion_del_producto()
    {
        Assert.Equal("15", Afectacion.Gravado.CodigoGratuito());
        Assert.Equal("21", Afectacion.Exonerado.CodigoGratuito());
        Assert.Equal("31", Afectacion.Inafecto.CodigoGratuito());

        var b = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE", null), Hoy, [(Libro, 1m, true)]);
        Assert.Equal("21", b.Lineas[0].CodigoAfectacion);
        Assert.Equal(0m, b.Lineas[0].Igv);
        Assert.Equal(45m, b.TotalGratuito);
        Assert.Equal(0m, b.IgvGratuito);
    }

    [Fact]
    public void En_el_xml_la_linea_gratuita_lleva_valor_referencial_y_precio_cero()
    {
        var raiz = Xml(ConBonificacion());

        var linea = raiz.Elements(Cac + "InvoiceLine").Last();
        Assert.Equal("10.00", linea.Element(Cbc + "LineExtensionAmount")!.Value);
        var referencia = linea.Element(Cac + "PricingReference")!.Element(Cac + "AlternativeConditionPrice")!;
        Assert.Equal("10.00", referencia.Element(Cbc + "PriceAmount")!.Value);
        Assert.Equal("02", referencia.Element(Cbc + "PriceTypeCode")!.Value);
        Assert.Equal("0.00", linea.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value);

        var impuestoLinea = linea.Element(Cac + "TaxTotal")!;
        Assert.Equal("1.80", impuestoLinea.Element(Cbc + "TaxAmount")!.Value);
        var categoria = impuestoLinea.Descendants(Cac + "TaxCategory").Single();
        Assert.Equal("18", categoria.Element(Cbc + "Percent")!.Value);
        Assert.Equal("15", categoria.Element(Cbc + "TaxExemptionReasonCode")!.Value);
        Assert.Equal("9996", categoria.Descendants(Cbc + "ID").Single().Value);

        // El IGV de lo gratuito va en su subtotal, pero no en el impuesto total ni en lo que se paga.
        var impuestos = raiz.Element(Cac + "TaxTotal")!;
        Assert.Equal("18.00", impuestos.Element(Cbc + "TaxAmount")!.Value);
        var gratuito = impuestos.Elements(Cac + "TaxSubtotal")
            .Single(s => s.Descendants(Cbc + "ID").Single().Value == "9996");
        Assert.Equal("10.00", gratuito.Element(Cbc + "TaxableAmount")!.Value);
        Assert.Equal("1.80", gratuito.Element(Cbc + "TaxAmount")!.Value);

        var totales = raiz.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal("100.00", totales.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("118.00", totales.Element(Cbc + "PayableAmount")!.Value);
        Assert.DoesNotContain(raiz.Elements(Cbc + "Note"), n => n.Attribute("languageLocaleID")!.Value == "1002");
    }

    [Fact]
    public void Un_comprobante_todo_gratis_suma_cero_y_lleva_la_leyenda()
    {
        var f = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Cinta, 3m, true)]);

        Assert.Equal(0m, f.Total);
        Assert.Equal(30m, f.TotalGratuito);
        Assert.True(f.EsGratuito);

        var raiz = Xml(f);
        Assert.Contains(raiz.Elements(Cbc + "Note"), n => n.Attribute("languageLocaleID")!.Value == "1002");
        Assert.Equal("CERO CON 00/100 SOLES", raiz.Elements(Cbc + "Note").First().Value);
        var subtotales = raiz.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal")
            .Select(s => s.Descendants(Cbc + "ID").Single().Value);
        Assert.Equal(["9996"], subtotales);

        Assert.NotEmpty(new GeneradorPdf().Generar(f, Emisor));
    }

    [Fact]
    public void Las_notas_no_descuentan_lo_entregado_gratis_pero_la_anulacion_lo_copia()
    {
        var f = Aceptado(ConBonificacion());
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");

        var ex = Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            serie, f, [], MotivoNotaCredito.DescuentoPorItem, "Descuento", Hoy, [], descuentos: [(2, 1m)]));
        Assert.Contains("se entregó gratis", ex.Message);

        // El descuento global solo mira lo cobrado: aquí, todo gravado.
        var global = Comprobante.EmitirNotaCredito(
            serie, f, [], MotivoNotaCredito.DescuentoGlobal, "Descuento", Hoy, [], descuentoGlobal: 11.80m);
        Assert.Equal(11.80m, global.Total);

        var anulacion = Comprobante.EmitirNotaCredito(serie, f, [], MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);
        Assert.Equal(118m, anulacion.Total);
        Assert.Equal(10m, anulacion.TotalGratuito);
        Assert.True(anulacion.Lineas[1].Gratuita);

        // Devolver la bonificación no acredita importe.
        var devolucion = Comprobante.EmitirNotaCredito(
            serie, f, [], MotivoNotaCredito.DevolucionPorItem, "Devuelve el regalo", Hoy, [(2, 1m)]);
        Assert.Equal(0m, devolucion.Total);
        Assert.Equal(10m, devolucion.TotalGratuito);
    }

    [Fact]
    public void El_resumen_diario_solo_informa_lo_cobrado()
    {
        var b = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE", null), Hoy,
            [(Tijeras, 1m, false), (Cinta, 1m, true)]);
        b.AplicarModoEnvio(ModoEnvioBoletas.ResumenDiario);
        var r = ResumenDiario.Crear([b], Hoy, 1);

        var raiz = XDocument.Parse(new GeneradorXmlBaja().Generar(r, [b], Emisor)).Root!;

        var pagos = raiz.Descendants(Sac + "BillingPayment")
            .ToDictionary(p => p.Element(Cbc + "InstructionID")!.Value, p => p.Element(Cbc + "PaidAmount")!.Value);
        // SUNAT rechaza el importe de operaciones gratuitas (05) en el resumen.
        Assert.Equal(new Dictionary<string, string> { ["01"] = "50.00" }, pagos);
        Assert.Equal("59.00", raiz.Descendants(Sac + "TotalAmount").Single().Value);
    }
}
