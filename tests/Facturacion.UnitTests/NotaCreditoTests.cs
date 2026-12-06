using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Firma;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class NotaCreditoTests
{
    private static readonly XNamespace Nc = GeneradorXmlUbl.Nc;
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

    private static readonly Producto Tijeras = Producto.Crear("P1", "Tijeras", "NIU", 50m);
    private static readonly Producto Cinta = Producto.Crear("P2", "Cinta", "NIU", 10m);

    /// <summary>Factura F001-1 aceptada: 2 tijeras (S/ 118) y 4 cintas (S/ 47.20).</summary>
    private static Comprobante FacturaAceptada()
    {
        var f = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", "AV. EJEMPLO 456"),
            new DateOnly(2026, 12, 4), [(Tijeras, 2m), (Cinta, 4m)]);
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return f;
    }

    private static Comprobante Nota(
        Comprobante original, MotivoNotaCredito motivo, IReadOnlyCollection<(int, decimal)>? items = null,
        IReadOnlyCollection<Comprobante>? previas = null, string serie = "FC01", Serie? serieNota = null) =>
        Comprobante.EmitirNotaCredito(
            serieNota ?? Serie.Crear(TipoComprobante.NotaCredito, serie), original, previas ?? [],
            motivo, "Devolución del cliente", Hoy, items ?? []);

    [Fact]
    public void La_anulacion_acredita_todo_el_comprobante_y_copia_el_cliente()
    {
        var f = FacturaAceptada();

        var n = Nota(f, MotivoNotaCredito.AnulacionOperacion);

        Assert.Equal(TipoComprobante.NotaCredito, n.Tipo);
        Assert.Equal("FC01-1", n.Numero);
        Assert.Equal(f.Total, n.Total);
        Assert.Equal(f.TotalIgv, n.TotalIgv);
        Assert.Equal("20000000002", n.ClienteNumeroDocumento);
        Assert.Equal("F001-1", n.ReferenciaNumero);
        Assert.Equal(TipoComprobante.Factura, n.ReferenciaTipo);
        Assert.Equal([1, 2], n.Lineas.Select(l => l.OrdenOriginal ?? 0));
    }

    [Fact]
    public void La_devolucion_por_item_acredita_solo_lo_pedido()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaCredito.DevolucionPorItem, [(2, 1m)]);

        var linea = Assert.Single(n.Lineas);
        Assert.Equal(1, linea.Orden);
        Assert.Equal(2, linea.OrdenOriginal);
        Assert.Equal("P2", linea.CodigoProducto);
        Assert.Equal(10.00m, n.TotalGravado);
        Assert.Equal(11.80m, n.Total);
    }

    [Fact]
    public void No_se_devuelve_mas_de_lo_que_queda_de_cada_linea()
    {
        var f = FacturaAceptada();
        var primera = Nota(f, MotivoNotaCredito.DevolucionPorItem, [(2, 3m)]);

        var ex = Assert.Throws<DomainException>(() =>
            Nota(f, MotivoNotaCredito.DevolucionPorItem, [(2, 2m)], [primera], serieNota: Serie.Crear(TipoComprobante.NotaCredito, "FC01")));

        Assert.Contains("solo quedan 1", ex.Message);
        // Lo que sí queda se puede devolver.
        Nota(f, MotivoNotaCredito.DevolucionPorItem, [(2, 1m)], [primera]);
    }

    [Fact]
    public void Devolver_en_partes_nunca_acredita_un_centimo_mas_que_la_linea()
    {
        // 1.5 h a 84.7458: la línea vale 127.12 + IGV 22.88. Media hora y luego una hora, redondeando cada
        // nota por separado, darían IGV 7.63 + 15.26 = 22.89: un céntimo más que lo facturado.
        var catering = Producto.Crear("SRV", "Catering", "ZZ", 84.7458m);
        var f = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Hoy, [(catering, 1.5m)]);
        f.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");

        var media = Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 0.5m)], serieNota: serie);
        var resto = Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 1m)], [media], serieNota: serie);

        Assert.Equal(7.63m, media.TotalIgv);
        Assert.Equal(f.TotalGravado, media.TotalGravado + resto.TotalGravado);
        Assert.Equal(f.TotalIgv, media.TotalIgv + resto.TotalIgv);
        Assert.Equal(f.Total, media.Total + resto.Total);
    }

    [Fact]
    public void Una_nota_rechazada_por_sunat_no_cuenta_para_el_saldo()
    {
        var f = FacturaAceptada();
        var rechazada = Nota(f, MotivoNotaCredito.AnulacionOperacion);
        rechazada.RegistrarEnvio(ResultadoEnvio.DesdeCdr("2116", "Rechazada", [], [1]), Ahora);

        var n = Nota(f, MotivoNotaCredito.AnulacionOperacion, previas: [rechazada]);

        Assert.Equal(f.Total, n.Total);
    }

    [Fact]
    public void Con_notas_previas_ya_no_cabe_una_anulacion_total()
    {
        var f = FacturaAceptada();
        var parcial = Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 1m)]);

        var ex = Assert.Throws<DomainException>(() => Nota(f, MotivoNotaCredito.DevolucionTotal, previas: [parcial]));

        Assert.Contains("ya tiene notas", ex.Message);
    }

    [Theory]
    [InlineData("BC01", "empiece con F")]
    public void La_serie_de_la_nota_lleva_la_letra_del_comprobante(string serie, string mensaje)
    {
        var ex = Assert.Throws<DomainException>(() => Nota(FacturaAceptada(), MotivoNotaCredito.AnulacionOperacion, serie: serie));
        Assert.Contains(mensaje, ex.Message);
    }

    [Fact]
    public void Solo_se_emite_sobre_un_comprobante_aceptado()
    {
        var pendiente = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Hoy, [(Tijeras, 1m)]);

        var ex = Assert.Throws<DomainException>(() => Nota(pendiente, MotivoNotaCredito.AnulacionOperacion));

        Assert.Contains("aceptado", ex.Message);
    }

    [Fact]
    public void Las_reglas_no_consumen_correlativo()
    {
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");
        var f = FacturaAceptada();

        Assert.Throws<DomainException>(() => Nota(f, MotivoNotaCredito.DevolucionPorItem, [(9, 1m)], serieNota: serie));
        Assert.Throws<DomainException>(() => Nota(f, MotivoNotaCredito.DevolucionPorItem, [], serieNota: serie));
        Assert.Throws<DomainException>(() => Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 0m)], serieNota: serie));
        Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(serie, f, [], MotivoNotaCredito.AnulacionOperacion, "  ", Hoy, []));

        Assert.Equal("FC01-1", Nota(f, MotivoNotaCredito.AnulacionOperacion, serieNota: serie).Numero);
    }

    [Fact]
    public void El_error_en_el_ruc_no_aplica_a_boletas()
    {
        var boleta = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null), Hoy, [(Cinta, 1m)]);
        boleta.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);

        Assert.Throws<DomainException>(() => Nota(boleta, MotivoNotaCredito.AnulacionErrorRuc, serie: "BC01"));
        Assert.Equal("BC01-1", Nota(boleta, MotivoNotaCredito.AnulacionOperacion, serie: "BC01").Numero);
    }

    [Theory]
    [InlineData(TipoComprobante.NotaCredito, "FC01")]
    [InlineData(TipoComprobante.NotaCredito, "BC01")]
    public void Las_series_de_notas_empiezan_con_F_o_B(TipoComprobante tipo, string codigo)
    {
        Assert.Equal(codigo, Serie.Crear(tipo, codigo).Codigo);
        Assert.Throws<DomainException>(() => Serie.Crear(tipo, "XC01"));
    }

    [Fact]
    public void Una_serie_de_notas_no_emite_facturas()
    {
        var ex = Assert.Throws<DomainException>(() => Comprobante.Emitir(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Hoy, [(Tijeras, 1m)]));
        Assert.Contains("nota de crédito", ex.Message);
    }

    [Fact]
    public void El_xml_es_un_creditnote_con_motivo_y_referencia()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaCredito.DevolucionPorItem, [(1, 1m)]);

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(n, Emisor)).Root!;

        Assert.Equal(Nc + "CreditNote", raiz.Name);
        Assert.Null(raiz.Element(Cbc + "InvoiceTypeCode"));
        Assert.Null(raiz.Element(Cac + "PaymentTerms"));
        var discrepancia = raiz.Element(Cac + "DiscrepancyResponse")!;
        Assert.Equal("F001-1", discrepancia.Element(Cbc + "ReferenceID")!.Value);
        Assert.Equal("07", discrepancia.Element(Cbc + "ResponseCode")!.Value);
        Assert.Equal("Devolución del cliente", discrepancia.Element(Cbc + "Description")!.Value);
        var referencia = raiz.Element(Cac + "BillingReference")!.Element(Cac + "InvoiceDocumentReference")!;
        Assert.Equal("F001-1", referencia.Element(Cbc + "ID")!.Value);
        Assert.Equal("01", referencia.Element(Cbc + "DocumentTypeCode")!.Value);

        var linea = Assert.Single(raiz.Elements(Cac + "CreditNoteLine"));
        Assert.Equal("1", linea.Element(Cbc + "CreditedQuantity")!.Value);
        Assert.Equal("59.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);

        // El orden de los elementos lo fija el esquema UBL: SUNAT rechaza un orden distinto.
        var orden = raiz.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.True(orden.IndexOf("DocumentCurrencyCode") < orden.IndexOf("DiscrepancyResponse"));
        Assert.True(orden.IndexOf("DiscrepancyResponse") < orden.IndexOf("BillingReference"));
        Assert.True(orden.IndexOf("BillingReference") < orden.IndexOf("Signature"));
    }

    [Fact]
    public void La_firma_de_la_nota_se_verifica()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaCredito.AnulacionOperacion);
        var firmado = new FirmadorXml(FirmadorXml.CrearCertificadoDePrueba(Emisor.Ruc)).Firmar(new GeneradorXmlUbl().Generar(n, Emisor));

        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(firmado.Xml);
        var firma = new SignedXml(doc);
        firma.LoadXml((XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);

        Assert.True(firma.CheckSignature());
    }

    [Fact]
    public void El_pdf_de_la_nota_se_genera()
    {
        var n = Nota(FacturaAceptada(), MotivoNotaCredito.DevolucionPorItem, [(2, 2m)]);
        n.RegistrarFirma("<CreditNote/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        var pdf = new GeneradorPdf().Generar(n, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.StartsWith("20000000001|07|FC01|1|", ContenidoQr.Generar(n, Emisor.Ruc));
    }
    private static Comprobante Descuento(
        Comprobante original, decimal? global = null, IReadOnlyCollection<(int, decimal)>? porItem = null,
        IReadOnlyCollection<Comprobante>? previas = null, int correlativo = 0)
    {
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");
        for (var i = 0; i < correlativo; i++) serie.SiguienteCorrelativo();
        return Comprobante.EmitirNotaCredito(
            serie, original, previas ?? [],
            global is null ? MotivoNotaCredito.DescuentoPorItem : MotivoNotaCredito.DescuentoGlobal,
            "Descuento por pronto pago", Hoy, [], global, porItem);
    }

    private static Comprobante Aceptar(Comprobante nota)
    {
        nota.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return nota;
    }

    [Fact]
    public void El_descuento_global_rebaja_el_importe_indicado_sin_devolver_unidades()
    {
        var f = FacturaAceptada(); // S/ 165.20

        var n = Descuento(f, global: 20m);

        var linea = Assert.Single(n.Lineas);
        Assert.Null(linea.OrdenOriginal);
        Assert.Equal("Descuento global sobre F001-1", linea.Descripcion);
        Assert.Equal(Catalogos.UnidadServicios, linea.UnidadMedida);
        Assert.Equal(16.95m, n.TotalGravado);
        Assert.Equal(3.05m, n.TotalIgv);
        Assert.Equal(20m, n.Total);
        Assert.Empty(Acreditado.PorLinea([Aceptar(n)]));

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(n, Emisor)).Root!;
        Assert.Equal("04", raiz.Element(Cac + "DiscrepancyResponse")!.Element(Cbc + "ResponseCode")!.Value);
        Assert.Equal("20.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        var cantidad = raiz.Element(Cac + "CreditNoteLine")!.Element(Cbc + "CreditedQuantity")!;
        Assert.Equal("ZZ", cantidad.Attribute("unitCode")!.Value);
    }

    [Fact]
    public void El_descuento_global_no_llega_a_lo_que_queda_del_comprobante()
    {
        var f = FacturaAceptada();
        var devolucion = Aceptar(Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 2m)])); // S/ 118, quedan 47.20

        var ex = Assert.Throws<DomainException>(() => Descuento(f, global: 47.20m, previas: [devolucion], correlativo: 1));
        Assert.Contains("S/ 47.20", ex.Message);
        Assert.Equal(47.19m, Descuento(f, global: 47.19m, previas: [devolucion], correlativo: 1).Total);
    }

    [Fact]
    public void El_descuento_por_item_rebaja_la_linea_y_la_devolucion_posterior_acredita_solo_el_saldo()
    {
        var f = FacturaAceptada(); // tijeras: 2 × 59 = S/ 118
        var descuento = Aceptar(Descuento(f, porItem: [(1, 10m)]));

        var linea = Assert.Single(descuento.Lineas);
        Assert.Equal(1, linea.OrdenOriginal);
        Assert.Equal("Descuento: Tijeras", linea.Descripcion);
        Assert.Equal(10m, descuento.Total);
        var acreditado = Acreditado.PorLinea([descuento])[1];
        Assert.Equal(0m, acreditado.Cantidad); // un descuento no devuelve unidades
        Assert.Equal(10m, acreditado.Importe);

        // Devolver todas las tijeras acredita lo que queda de la línea, no el precio completo.
        var devolucion = Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 2m)], [descuento], serieNota: SerieEn(1));
        Assert.Equal(108m, devolucion.Total);
    }

    [Fact]
    public void Tras_un_descuento_grande_no_se_devuelve_parte_a_precio_completo()
    {
        var f = FacturaAceptada();
        var descuento = Aceptar(Descuento(f, porItem: [(1, 100m)])); // a las tijeras les quedan S/ 18

        var ex = Assert.Throws<DomainException>(() =>
            Nota(f, MotivoNotaCredito.DevolucionPorItem, [(1, 1m)], [descuento], serieNota: SerieEn(1)));
        Assert.Contains("tuvo un descuento", ex.Message);
        Assert.Contains("S/ 18.00", ex.Message);
    }

    [Fact]
    public void Los_descuentos_validan_importes_y_datos_del_motivo()
    {
        var f = FacturaAceptada();

        Assert.Contains("mayor que cero", Assert.Throws<DomainException>(() => Descuento(f, global: 0m)).Message);
        Assert.Contains("2 decimales", Assert.Throws<DomainException>(() => Descuento(f, global: 1.005m)).Message);
        Assert.Contains("Indica a qué ítems", Assert.Throws<DomainException>(() => Descuento(f, porItem: [])).Message);
        Assert.Contains("no tiene ítem 9", Assert.Throws<DomainException>(() => Descuento(f, porItem: [(9, 1m)])).Message);
        Assert.Contains("menor que lo que queda de la línea",
            Assert.Throws<DomainException>(() => Descuento(f, porItem: [(2, 47.20m)])).Message);
        Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            SerieEn(0), f, [], MotivoNotaCredito.DescuentoGlobal, "x", Hoy, [(1, 1m)], 5m));
        Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            SerieEn(0), f, [], MotivoNotaCredito.AnulacionOperacion, "x", Hoy, [], 5m));
    }

    [Fact]
    public void Los_descuentos_no_aplican_a_boletas()
    {
        var boleta = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "-", "CLIENTES VARIOS", null), Hoy, [(Tijeras, 1m)]);
        boleta.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);

        var ex = Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "BC01"), boleta, [], MotivoNotaCredito.DescuentoGlobal, "x", Hoy, [], 5m));
        Assert.Contains("solo aplican a facturas", ex.Message);
    }

    [Fact]
    public void Con_un_descuento_vigente_ya_no_cabe_anular_todo()
    {
        var f = FacturaAceptada();
        var descuento = Aceptar(Descuento(f, global: 5m));

        Assert.Throws<DomainException>(() => Nota(f, MotivoNotaCredito.AnulacionOperacion, previas: [descuento], serieNota: SerieEn(1)));
    }

    private static Serie SerieEn(int ultimo)
    {
        var serie = Serie.Crear(TipoComprobante.NotaCredito, "FC01");
        for (var i = 0; i < ultimo; i++) serie.SiguienteCorrelativo();
        return serie;
    }
}
