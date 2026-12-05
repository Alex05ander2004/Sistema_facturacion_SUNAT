using System.Globalization;
using System.Xml.Linq;
using Facturacion.Application;
using Facturacion.Domain;

namespace Facturacion.Infrastructure.Ubl;

/// <summary>
/// Arma el XML UBL 2.1 de factura, boleta o nota de crédito según la guía de SUNAT.
/// Por ahora cubre ventas internas gravadas con IGV (catálogo 51: 0101, catálogo 07: 10).
/// </summary>
public sealed class GeneradorXmlUbl : IGeneradorXml
{
    public static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace Nc = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    public static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    public string Generar(Comprobante c, Emisor emisor)
    {
        var moneda = c.Moneda;
        var esNota = c.Tipo == TipoComprobante.NotaCredito;

        var raiz = new XElement(esNota ? Nc + "CreditNote" : Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ds", Ds),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),

            // Aquí el firmador inserta la firma digital.
            new XElement(Ext + "UBLExtensions",
                new XElement(Ext + "UBLExtension",
                    new XElement(Ext + "ExtensionContent"))),

            new XElement(Cbc + "UBLVersionID", "2.1"),
            new XElement(Cbc + "CustomizationID", "2.0"),
            new XElement(Cbc + "ID", c.Numero),
            new XElement(Cbc + "IssueDate", c.FechaEmision.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            esNota
                ? null
                : new XElement(Cbc + "InvoiceTypeCode",
                    new XAttribute("listID", Catalogos.TipoOperacionVentaInterna), c.Tipo.Codigo()),
            new XElement(Cbc + "Note",
                new XAttribute("languageLocaleID", "1000"), new XCData(MontoEnLetras.Convertir(c.Total))),
            new XElement(Cbc + "DocumentCurrencyCode", moneda),

            esNota ? ReferenciaNota(c) : null,

            Firma(emisor),
            Emisor(emisor),
            Cliente(c),
            c.Tipo == TipoComprobante.Factura ? FormaDePagoContado() : null,
            TotalImpuestos(c.TotalGravado, c.TotalIgv, moneda, porcentaje: null),

            new XElement(Cac + "LegalMonetaryTotal",
                Monto("LineExtensionAmount", c.TotalGravado, moneda),
                Monto("TaxInclusiveAmount", c.Total, moneda),
                Monto("PayableAmount", c.Total, moneda)),

            c.Lineas.Select(l => Linea(l, moneda, esNota)));

        return new XDocument(new XDeclaration("1.0", "utf-8", "no"), raiz).Declaration + Environment.NewLine
            + raiz.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Motivo (catálogo 09) y comprobante que la nota modifica.</summary>
    private static IEnumerable<XElement> ReferenciaNota(Comprobante c)
    {
        if (c.ReferenciaNumero is null || c.ReferenciaTipo is null || c.MotivoNota is null)
            throw new InvalidOperationException($"La nota {c.Numero} no indica qué comprobante modifica.");

        yield return new XElement(Cac + "DiscrepancyResponse",
            new XElement(Cbc + "ReferenceID", c.ReferenciaNumero),
            new XElement(Cbc + "ResponseCode", c.MotivoNota.Value.Codigo()),
            new XElement(Cbc + "Description", new XCData(c.SustentoNota ?? c.MotivoNota.Value.Descripcion())));
        yield return new XElement(Cac + "BillingReference",
            new XElement(Cac + "InvoiceDocumentReference",
                new XElement(Cbc + "ID", c.ReferenciaNumero),
                new XElement(Cbc + "DocumentTypeCode", c.ReferenciaTipo.Value.Codigo())));
    }

    private static XElement Firma(Emisor emisor) =>
        new(Cac + "Signature",
            new XElement(Cbc + "ID", emisor.Ruc),
            new XElement(Cac + "SignatoryParty",
                new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", emisor.Ruc)),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", new XCData(emisor.RazonSocial)))),
            new XElement(Cac + "DigitalSignatureAttachment",
                new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#SignatureSP"))));

    private static XElement Emisor(Emisor e) =>
        new(Cac + "AccountingSupplierParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification",
                    new XElement(Cbc + "ID", new XAttribute("schemeID", TipoDocumentoIdentidad.Ruc.Codigo()), e.Ruc)),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", new XCData(e.NombreComercial))),
                new XElement(Cac + "PartyLegalEntity",
                    new XElement(Cbc + "RegistrationName", new XCData(e.RazonSocial)),
                    new XElement(Cac + "RegistrationAddress",
                        new XElement(Cbc + "ID", e.Ubigeo),
                        // 0000: domicilio fiscal (sin establecimiento anexo).
                        new XElement(Cbc + "AddressTypeCode", "0000"),
                        new XElement(Cbc + "CityName", e.Provincia),
                        new XElement(Cbc + "CountrySubentity", e.Departamento),
                        new XElement(Cbc + "District", e.Distrito),
                        new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", new XCData(e.Direccion))),
                        new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", "PE"))))));

    private static XElement Cliente(Comprobante c) =>
        new(Cac + "AccountingCustomerParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification",
                    new XElement(Cbc + "ID",
                        new XAttribute("schemeID", c.ClienteTipoDocumento.Codigo()), c.ClienteNumeroDocumento)),
                new XElement(Cac + "PartyLegalEntity",
                    new XElement(Cbc + "RegistrationName", new XCData(c.ClienteRazonSocial)),
                    c.ClienteDireccion is null
                        ? null
                        : new XElement(Cac + "RegistrationAddress",
                            new XElement(Cac + "AddressLine",
                                new XElement(Cbc + "Line", new XCData(c.ClienteDireccion)))))));

    private static XElement FormaDePagoContado() =>
        new(Cac + "PaymentTerms",
            new XElement(Cbc + "ID", "FormaPago"),
            new XElement(Cbc + "PaymentMeansID", "Contado"));

    private static XElement TotalImpuestos(decimal baseImponible, decimal igv, string moneda, decimal? porcentaje) =>
        new(Cac + "TaxTotal",
            Monto("TaxAmount", igv, moneda),
            new XElement(Cac + "TaxSubtotal",
                Monto("TaxableAmount", baseImponible, moneda),
                Monto("TaxAmount", igv, moneda),
                new XElement(Cac + "TaxCategory",
                    porcentaje is null
                        ? null
                        : new XElement(Cbc + "Percent", Numero(porcentaje.Value * 100)),
                    porcentaje is null
                        ? null
                        : new XElement(Cbc + "TaxExemptionReasonCode", Catalogos.AfectacionGravado),
                    new XElement(Cac + "TaxScheme",
                        new XElement(Cbc + "ID", Catalogos.TributoIgv),
                        new XElement(Cbc + "Name", "IGV"),
                        new XElement(Cbc + "TaxTypeCode", "VAT")))));

    private static XElement Linea(ComprobanteLinea l, string moneda, bool esNota) =>
        new(Cac + (esNota ? "CreditNoteLine" : "InvoiceLine"),
            new XElement(Cbc + "ID", l.Orden),
            new XElement(Cbc + (esNota ? "CreditedQuantity" : "InvoicedQuantity"),
                new XAttribute("unitCode", l.UnidadMedida), Numero(l.Cantidad)),
            Monto("LineExtensionAmount", l.ValorVenta, moneda),
            new XElement(Cac + "PricingReference",
                new XElement(Cac + "AlternativeConditionPrice",
                    Monto("PriceAmount", l.PrecioUnitario, moneda),
                    // Catálogo 16, 01: precio unitario con IGV.
                    new XElement(Cbc + "PriceTypeCode", "01"))),
            TotalImpuestos(l.ValorVenta, l.Igv, moneda, Montos.TasaIgv),
            new XElement(Cac + "Item",
                new XElement(Cbc + "Description", new XCData(l.Descripcion)),
                new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", l.CodigoProducto))),
            new XElement(Cac + "Price", Monto("PriceAmount", l.ValorUnitario, moneda, decimales: 4)));

    private static XElement Monto(string nombre, decimal valor, string moneda, int decimales = 2) =>
        new(Cbc + nombre, new XAttribute("currencyID", moneda),
            valor.ToString(decimales == 2 ? "0.00" : "0.00##", CultureInfo.InvariantCulture));

    private static string Numero(decimal valor) => valor.ToString("0.####", CultureInfo.InvariantCulture);
}
