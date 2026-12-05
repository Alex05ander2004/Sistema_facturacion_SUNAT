using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class NotaDebitoTests
{
    private static readonly XNamespace Nd = GeneradorXmlUbl.Nd;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly DateOnly Hoy = new(2026, 12, 5);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static Comprobante FacturaAceptada()
    {
        var f = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", "AV. EJEMPLO 456"),
            new DateOnly(2026, 12, 4), [(Producto.Crear("P1", "Tijeras", "NIU", 50m), 2m)]);
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return f;
    }

    private static (string, decimal, decimal, Afectacion) Concepto(string d, decimal valor, Afectacion a, decimal cantidad = 1m) =>
        (d, cantidad, valor, a);

    private static Comprobante Nota(
        Comprobante original, MotivoNotaDebito motivo,
        params (string, decimal, decimal, Afectacion)[] conceptos) =>
        Comprobante.EmitirNotaDebito(
            Serie.Crear(TipoComprobante.NotaDebito, original.Serie[0] == 'F' ? "FD01" : "BD01"), original,
            motivo, "Pago fuera de plazo", Hoy, conceptos);

    [Fact]
    public void Suma_por_separado_lo_gravado_y_lo_inafecto()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaDebito.InteresesMora,
            Concepto("Intereses moratorios", 4.5m, Afectacion.Inafecto),
            Concepto("Gastos de cobranza", 10m, Afectacion.Gravado));

        Assert.Equal("FD01-1", n.Numero);
        Assert.Equal(TipoComprobante.NotaDebito, n.Tipo);
        Assert.Equal(10.00m, n.TotalGravado);
        Assert.Equal(4.50m, n.TotalInafecto);
        Assert.Equal(1.80m, n.TotalIgv);
        Assert.Equal(16.30m, n.Total);
        var inafecta = n.Lineas[0];
        Assert.Equal(0m, inafecta.Igv);
        Assert.Equal(4.50m, inafecta.PrecioUnitario);
        Assert.Equal(11.80m, n.Lineas[1].PrecioUnitario);
        Assert.Equal("F001-1", n.ReferenciaNumero);
        Assert.Equal("CLIENTE S.A.C.", n.ClienteRazonSocial);
    }

    [Fact]
    public void Las_reglas_no_consumen_correlativo()
    {
        var serie = Serie.Crear(TipoComprobante.NotaDebito, "FD01");
        var f = FacturaAceptada();
        Comprobante Emitir(string sustento, params (string, decimal, decimal, Afectacion)[] c) =>
            Comprobante.EmitirNotaDebito(serie, f, MotivoNotaDebito.AumentoValor, sustento, Hoy, c);

        Assert.Throws<DomainException>(() => Emitir("ok"));
        Assert.Throws<DomainException>(() => Emitir("", Concepto("Ajuste", 1m, Afectacion.Gravado)));
        Assert.Throws<DomainException>(() => Emitir("ok", Concepto(" ", 1m, Afectacion.Gravado)));
        Assert.Throws<DomainException>(() => Emitir("ok", Concepto("Ajuste", 0m, Afectacion.Gravado)));
        Assert.Throws<DomainException>(() => Emitir("ok", Concepto("Ajuste", 1m, Afectacion.Gravado, cantidad: -1)));
        Assert.Throws<DomainException>(() => Emitir("ok", Concepto("Ajuste", 1.00001m, Afectacion.Gravado)));
        Assert.Throws<DomainException>(() => Emitir("ok", Concepto("Ajuste", 1m, (Afectacion)0)));

        Assert.Equal("FD01-1", Emitir("ok", Concepto("Ajuste", 1m, Afectacion.Gravado)).Numero);
    }

    [Fact]
    public void Solo_sobre_comprobantes_aceptados_y_con_la_letra_de_su_serie()
    {
        var pendiente = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Hoy,
            [(Producto.Crear("P1", "Tijeras", "NIU", 50m), 1m)]);
        var concepto = new[] { Concepto("Ajuste", 1m, Afectacion.Gravado) };

        var noAceptado = Assert.Throws<DomainException>(() => Nota(pendiente, MotivoNotaDebito.AumentoValor, concepto));
        var serieAjena = Assert.Throws<DomainException>(() => Comprobante.EmitirNotaDebito(
            Serie.Crear(TipoComprobante.NotaDebito, "BD01"), FacturaAceptada(), MotivoNotaDebito.AumentoValor, "x", Hoy, concepto));
        var serieDeCredito = Assert.Throws<DomainException>(() => Comprobante.EmitirNotaDebito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), FacturaAceptada(), MotivoNotaDebito.AumentoValor, "x", Hoy, concepto));

        Assert.Contains("aceptado", noAceptado.Message);
        Assert.Contains("empiece con F", serieAjena.Message);
        Assert.Contains("no es de notas de débito", serieDeCredito.Message);
    }

    [Fact]
    public void Una_nota_de_debito_no_cuenta_como_devolucion_para_las_notas_de_credito()
    {
        var f = FacturaAceptada();
        var debito = Nota(f, MotivoNotaDebito.AumentoValor, Concepto("Ajuste", 5m, Afectacion.Gravado));

        var credito = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [debito],
            MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);

        Assert.Equal(f.Total, credito.Total);
    }

    [Fact]
    public void El_xml_es_un_debitnote_con_totales_requeridos_y_subtotal_inafecto()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaDebito.InteresesMora,
            Concepto("Intereses moratorios", 4.5m, Afectacion.Inafecto),
            Concepto("Gastos de cobranza", 10m, Afectacion.Gravado));

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(n, Emisor)).Root!;

        Assert.Equal(Nd + "DebitNote", raiz.Name);
        Assert.Null(raiz.Element(Cbc + "InvoiceTypeCode"));
        Assert.Equal("01", raiz.Element(Cac + "DiscrepancyResponse")!.Element(Cbc + "ResponseCode")!.Value);
        Assert.Null(raiz.Element(Cac + "LegalMonetaryTotal"));
        var totales = raiz.Element(Cac + "RequestedMonetaryTotal")!;
        Assert.Equal("14.50", totales.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("16.30", totales.Element(Cbc + "PayableAmount")!.Value);

        var subtotales = raiz.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal").ToList();
        Assert.Equal(["1000", "9998"], subtotales.Select(t => t.Descendants(Cbc + "ID").Single().Value));
        Assert.Equal("4.50", subtotales[1].Element(Cbc + "TaxableAmount")!.Value);
        Assert.Equal("0.00", subtotales[1].Element(Cbc + "TaxAmount")!.Value);

        var lineas = raiz.Elements(Cac + "DebitNoteLine").ToList();
        Assert.Equal(2, lineas.Count);
        Assert.Equal("1", lineas[0].Element(Cbc + "DebitedQuantity")!.Value);
        Assert.Equal("30", lineas[0].Descendants(Cbc + "TaxExemptionReasonCode").Single().Value);
        Assert.Equal("10", lineas[1].Descendants(Cbc + "TaxExemptionReasonCode").Single().Value);
        // Un concepto no es un producto del catálogo: no lleva código de ítem.
        Assert.Empty(lineas[0].Descendants(Cac + "SellersItemIdentification"));
    }

    [Fact]
    public void El_pdf_y_el_qr_de_la_nota_de_debito()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaDebito.OtrosConceptos, Concepto("Penalidad", 5m, Afectacion.Inafecto));
        n.RegistrarFirma("<DebitNote/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        Assert.Equal("%PDF", Encoding.ASCII.GetString(new GeneradorPdf().Generar(n, Emisor), 0, 4));
        Assert.StartsWith("20000000001|08|FD01|1|0.00|5.00|", ContenidoQr.Generar(n, Emisor.Ruc));
    }
}
