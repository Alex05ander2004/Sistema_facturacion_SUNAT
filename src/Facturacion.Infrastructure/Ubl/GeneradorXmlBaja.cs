using System.Globalization;
using System.Xml.Linq;
using Facturacion.Application;
using Facturacion.Domain;

namespace Facturacion.Infrastructure.Ubl;

/// <summary>
/// Arma el XML VoidedDocuments de la comunicación de baja. A diferencia de los comprobantes, sigue el
/// esquema propio de SUNAT sobre UBL 2.0 (UBLVersionID 2.0, CustomizationID 1.0).
/// </summary>
public sealed class GeneradorXmlBaja : IGeneradorXmlBaja
{
    public static readonly XNamespace Vd = "urn:sunat:names:specification:ubl:peru:schema:xsd:VoidedDocuments-1";
    public static readonly XNamespace Sac = "urn:sunat:names:specification:ubl:peru:schema:xsd:SunatAggregateComponents-1";
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Ext = GeneradorXmlUbl.Ext;

    public string Generar(ComunicacionBaja b, Emisor emisor)
    {
        var raiz = new XElement(Vd + "VoidedDocuments",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ds", GeneradorXmlUbl.Ds),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "sac", Sac),

            // Aquí el firmador inserta la firma digital.
            new XElement(Ext + "UBLExtensions",
                new XElement(Ext + "UBLExtension",
                    new XElement(Ext + "ExtensionContent"))),

            new XElement(Cbc + "UBLVersionID", "2.0"),
            new XElement(Cbc + "CustomizationID", "1.0"),
            new XElement(Cbc + "ID", b.Identificador),
            // ReferenceDate: emisión del comprobante que se da de baja. IssueDate: generación de esta comunicación.
            new XElement(Cbc + "ReferenceDate", Fecha(b.ComprobanteFecha)),
            new XElement(Cbc + "IssueDate", Fecha(b.Fecha)),

            new XElement(Cac + "Signature",
                new XElement(Cbc + "ID", emisor.Ruc),
                new XElement(Cac + "SignatoryParty",
                    new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", emisor.Ruc)),
                    new XElement(Cac + "PartyName", new XElement(Cbc + "Name", new XCData(emisor.RazonSocial)))),
                new XElement(Cac + "DigitalSignatureAttachment",
                    new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#SignatureSP")))),

            new XElement(Cac + "AccountingSupplierParty",
                new XElement(Cbc + "CustomerAssignedAccountID", emisor.Ruc),
                new XElement(Cbc + "AdditionalAccountID", TipoDocumentoIdentidad.Ruc.Codigo()),
                new XElement(Cac + "Party",
                    new XElement(Cac + "PartyLegalEntity",
                        new XElement(Cbc + "RegistrationName", new XCData(emisor.RazonSocial))))),

            new XElement(Sac + "VoidedDocumentsLine",
                new XElement(Cbc + "LineID", 1),
                new XElement(Cbc + "DocumentTypeCode", b.ComprobanteTipo.Codigo()),
                new XElement(Sac + "DocumentSerialID", b.ComprobanteSerie),
                new XElement(Sac + "DocumentNumberID", b.ComprobanteCorrelativo),
                new XElement(Sac + "VoidReasonDescription", new XCData(b.Motivo))));

        return new XDocument(new XDeclaration("1.0", "utf-8", "no"), raiz).Declaration + Environment.NewLine
            + raiz.ToString(SaveOptions.DisableFormatting);
    }

    private static string Fecha(DateOnly f) => f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
