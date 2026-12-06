using System.Globalization;
using System.Xml.Linq;
using Facturacion.Application;
using Facturacion.Domain;

namespace Facturacion.Infrastructure.Ubl;

/// <summary>
/// Arma el XML de una baja. A diferencia de los comprobantes, sigue esquemas propios de SUNAT sobre UBL 2.0:
/// VoidedDocuments (RA, CustomizationID 1.0) para facturas y sus notas, y SummaryDocuments (RC,
/// CustomizationID 1.1) con estado 3 para boletas y sus notas. El mismo SummaryDocuments, con estado 1,
/// informa boletas y notas cuando la empresa las envía por resumen diario.
/// </summary>
public sealed class GeneradorXmlBaja : IGeneradorXmlBaja
{
    public static readonly XNamespace Vd = "urn:sunat:names:specification:ubl:peru:schema:xsd:VoidedDocuments-1";
    public static readonly XNamespace Sd = "urn:sunat:names:specification:ubl:peru:schema:xsd:SummaryDocuments-1";
    public static readonly XNamespace Sac = "urn:sunat:names:specification:ubl:peru:schema:xsd:SunatAggregateComponents-1";
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Ext = GeneradorXmlUbl.Ext;

    /// <summary>Estado de la línea del resumen diario: 1 = adicionar (informa el comprobante).</summary>
    public const string EstadoAdicionar = "1";

    /// <summary>Estado de la línea del resumen diario: 3 = anulado (2 modifica, que el sistema no usa).</summary>
    public const string EstadoAnulado = "3";

    public string Generar(ComunicacionBaja b, Comprobante c, Emisor emisor)
    {
        if (c.Id != b.ComprobanteId)
            throw new ArgumentException("El comprobante no es el de esta baja.", nameof(c));

        var resumen = b.Medio == MedioBaja.ResumenDiario;
        // ReferenceDate: emisión del comprobante que se da de baja. IssueDate: generación de este documento.
        return Documento(resumen, b.Identificador, b.ComprobanteFecha, b.Fecha, emisor,
            [resumen ? LineaResumen(c, 1, EstadoAnulado) : LineaBaja(b)]);
    }

    /// <summary>Resumen diario que informa (estado 1) boletas y notas de una misma fecha de emisión, una línea por comprobante.</summary>
    public string Generar(ResumenDiario r, IReadOnlyCollection<Comprobante> comprobantes, Emisor emisor)
    {
        var porId = comprobantes.ToDictionary(c => c.Id);
        var lineas = r.Lineas.OrderBy(l => l.Orden)
            .Select(l => porId.TryGetValue(l.ComprobanteId, out var c)
                ? LineaResumen(c, l.Orden, EstadoAdicionar)
                : throw new ArgumentException($"Falta el comprobante {l.ComprobanteNumero} del resumen.", nameof(comprobantes)))
            .ToList();
        return Documento(true, r.Identificador, r.FechaEmision, r.Fecha, emisor, lineas);
    }

    private static string Documento(
        bool resumen, string identificador, DateOnly referencia, DateOnly emision, Emisor emisor, IEnumerable<XElement> lineas)
    {
        var raiz = new XElement(resumen ? Sd + "SummaryDocuments" : Vd + "VoidedDocuments",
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
            new XElement(Cbc + "CustomizationID", resumen ? "1.1" : "1.0"),
            new XElement(Cbc + "ID", identificador),
            new XElement(Cbc + "ReferenceDate", Fecha(referencia)),
            new XElement(Cbc + "IssueDate", Fecha(emision)),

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

            lineas);

        return new XDocument(new XDeclaration("1.0", "utf-8", "no"), raiz).Declaration + Environment.NewLine
            + raiz.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement LineaBaja(ComunicacionBaja b) =>
        new(Sac + "VoidedDocumentsLine",
            new XElement(Cbc + "LineID", 1),
            new XElement(Cbc + "DocumentTypeCode", b.ComprobanteTipo.Codigo()),
            new XElement(Sac + "DocumentSerialID", b.ComprobanteSerie),
            new XElement(Sac + "DocumentNumberID", b.ComprobanteCorrelativo),
            new XElement(Sac + "VoidReasonDescription", new XCData(b.Motivo)));

    /// <summary>
    /// Línea del resumen diario con el comprobante tal como se emitió (cliente, importes y, en una nota,
    /// la boleta que modifica) y su estado: 1 lo informa, 3 lo anula. El resumen no lleva motivo de baja.
    /// </summary>
    private static XElement LineaResumen(Comprobante c, int numeroLinea, string estado)
    {
        var moneda = c.Moneda;
        return new XElement(Sac + "SummaryDocumentsLine",
            new XElement(Cbc + "LineID", numeroLinea),
            new XElement(Cbc + "DocumentTypeCode", c.Tipo.Codigo()),
            new XElement(Cbc + "ID", c.Numero),
            new XElement(Cac + "AccountingCustomerParty",
                new XElement(Cbc + "CustomerAssignedAccountID", c.ClienteNumeroDocumento),
                new XElement(Cbc + "AdditionalAccountID", c.ClienteTipoDocumento.Codigo())),
            c is { ReferenciaNumero: { } refNumero, ReferenciaTipo: { } refTipo }
                ? new XElement(Cac + "BillingReference",
                    new XElement(Cac + "InvoiceDocumentReference",
                        new XElement(Cbc + "ID", refNumero),
                        new XElement(Cbc + "DocumentTypeCode", refTipo.Codigo())))
                : null,
            new XElement(Cac + "Status", new XElement(Cbc + "ConditionCode", estado)),
            Monto(Sac + "TotalAmount", c.Total, moneda),
            // Importes por tipo de operación (catálogo 11): 01 gravadas, 02 exoneradas, 03 inafectas. Lo entregado gratis
            // no va: el servicio de SUNAT rechaza el 05 (error 2256), y no forma parte del total.
            c.TotalGravado > 0 || c.TotalExonerado + c.TotalInafecto == 0 ? Pago(c.TotalGravado, "01", moneda) : null,
            c.TotalExonerado > 0 ? Pago(c.TotalExonerado, "02", moneda) : null,
            c.TotalInafecto > 0 ? Pago(c.TotalInafecto, "03", moneda) : null,
            new XElement(Cac + "TaxTotal",
                Monto(Cbc + "TaxAmount", c.TotalIgv, moneda),
                new XElement(Cac + "TaxSubtotal",
                    Monto(Cbc + "TaxAmount", c.TotalIgv, moneda),
                    // SUNAT exige la tasa del tributo en la línea del resumen (error 2992 si falta).
                    new XElement(Cac + "TaxCategory",
                        new XElement(Cbc + "Percent", (Montos.TasaIgv * 100).ToString("0.00", CultureInfo.InvariantCulture)),
                        new XElement(Cac + "TaxScheme",
                            new XElement(Cbc + "ID", Catalogos.TributoIgv),
                            new XElement(Cbc + "Name", "IGV"),
                            new XElement(Cbc + "TaxTypeCode", "VAT"))))));
    }

    private static XElement Pago(decimal monto, string tipo, string moneda) =>
        new(Sac + "BillingPayment",
            Monto(Cbc + "PaidAmount", monto, moneda),
            new XElement(Cbc + "InstructionID", tipo));

    private static XElement Monto(XName nombre, decimal monto, string moneda) =>
        new(nombre, new XAttribute("currencyID", moneda), monto.ToString("0.00", CultureInfo.InvariantCulture));

    private static string Fecha(DateOnly f) => f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
