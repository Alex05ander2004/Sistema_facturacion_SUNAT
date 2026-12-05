using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Firma;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class XmlYFirmaTests
{
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static Comprobante Factura()
    {
        var serie = Serie.Crear(TipoComprobante.Factura, "F001");
        var cliente = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE & ASOCIADOS S.A.C.", "AV. EJEMPLO 456");
        var producto = Producto.Crear("P001", "Tijeras", "NIU", 50m);
        return Comprobante.Emitir(serie, cliente, new DateOnly(2026, 12, 4), [(producto, 2m)]);
    }

    [Fact]
    public void Genera_la_cabecera_y_los_totales_que_pide_sunat()
    {
        var xml = XDocument.Parse(new GeneradorXmlUbl().Generar(Factura(), Emisor));
        var raiz = xml.Root!;

        Assert.Equal("2.1", raiz.Element(Cbc + "UBLVersionID")!.Value);
        Assert.Equal("F001-1", raiz.Element(Cbc + "ID")!.Value);
        Assert.Equal("2026-12-04", raiz.Element(Cbc + "IssueDate")!.Value);

        var tipo = raiz.Element(Cbc + "InvoiceTypeCode")!;
        Assert.Equal("01", tipo.Value);
        Assert.Equal("0101", tipo.Attribute("listID")!.Value);

        Assert.Equal("CIENTO DIECIOCHO CON 00/100 SOLES", raiz.Element(Cbc + "Note")!.Value);
        Assert.Equal("18.00", raiz.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("118.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        Assert.Equal("Contado", raiz.Element(Cac + "PaymentTerms")!.Element(Cbc + "PaymentMeansID")!.Value);
    }

    [Fact]
    public void Genera_cada_linea_con_igv_gravado_y_precios_con_y_sin_igv()
    {
        var linea = XDocument.Parse(new GeneradorXmlUbl().Generar(Factura(), Emisor)).Root!
            .Element(Cac + "InvoiceLine")!;

        Assert.Equal("2", linea.Element(Cbc + "InvoicedQuantity")!.Value);
        Assert.Equal("100.00", linea.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("59.00", linea.Descendants(Cac + "AlternativeConditionPrice").Single().Element(Cbc + "PriceAmount")!.Value);
        Assert.Equal("50.00", linea.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value);

        var categoria = linea.Descendants(Cac + "TaxCategory").Single();
        Assert.Equal("18", categoria.Element(Cbc + "Percent")!.Value);
        Assert.Equal("10", categoria.Element(Cbc + "TaxExemptionReasonCode")!.Value);
        Assert.Equal("1000", categoria.Descendants(Cbc + "ID").Single().Value);
    }

    [Fact]
    public void Una_boleta_no_lleva_forma_de_pago()
    {
        var serie = Serie.Crear(TipoComprobante.Boleta, "B001");
        var cliente = Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null);
        var boleta = Comprobante.Emitir(serie, cliente, new DateOnly(2026, 12, 4),
            [(Producto.Crear("P1", "Café", "NIU", 5m), 1m)]);

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(boleta, Emisor)).Root!;

        Assert.Equal("03", raiz.Element(Cbc + "InvoiceTypeCode")!.Value);
        Assert.Null(raiz.Element(Cac + "PaymentTerms"));
    }

    [Fact]
    public void La_firma_queda_en_extension_content_y_es_valida()
    {
        var certificado = FirmadorXml.CrearCertificadoDePrueba(Emisor.Ruc);
        var resultado = new FirmadorXml(certificado).Firmar(new GeneradorXmlUbl().Generar(Factura(), Emisor));

        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(resultado.Xml);
        var firmas = doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        var firma = Assert.Single(firmas.Cast<XmlElement>());

        Assert.Equal("ExtensionContent", firma.ParentNode!.LocalName);
        Assert.Equal(FirmadorXml.IdFirma, firma.GetAttribute("Id"));
        Assert.False(string.IsNullOrEmpty(resultado.Hash));

        var verificador = new SignedXml(doc);
        verificador.LoadXml(firma);
        Assert.True(verificador.CheckSignature(certificado, verifySignatureOnly: true));
    }

    [Fact]
    public void Si_alguien_altera_el_xml_firmado_la_firma_deja_de_ser_valida()
    {
        var certificado = FirmadorXml.CrearCertificadoDePrueba(Emisor.Ruc);
        var resultado = new FirmadorXml(certificado).Firmar(new GeneradorXmlUbl().Generar(Factura(), Emisor));

        var alterado = resultado.Xml.Replace(">118.00<", ">11.80<");
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(alterado);
        var verificador = new SignedXml(doc);
        verificador.LoadXml((XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);

        Assert.False(verificador.CheckSignature(certificado, verifySignatureOnly: true));
    }
}
