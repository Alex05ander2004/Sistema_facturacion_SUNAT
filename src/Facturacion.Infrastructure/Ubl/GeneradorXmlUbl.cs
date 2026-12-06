using System.Globalization;
using System.Xml.Linq;
using Facturacion.Application;
using Facturacion.Domain;

namespace Facturacion.Infrastructure.Ubl;

/// <summary>
/// Arma el XML UBL 2.1 de factura, boleta, nota de crédito o nota de débito según las guías de SUNAT.
/// Cubre ventas internas (catálogo 51: 0101) con líneas gravadas (catálogo 07: 10), exoneradas (20) o inafectas (30),
/// y líneas entregadas gratis como bonificación (15, 21 o 31).
/// </summary>
public sealed class GeneradorXmlUbl : IGeneradorXml
{
    public static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace Nc = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public static readonly XNamespace Nd = "urn:oasis:names:specification:ubl:schema:xsd:DebitNote-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    public static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    public string Generar(Comprobante c, Emisor emisor)
    {
        var moneda = c.Moneda;
        var esNota = c.Tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito;
        var nombreRaiz = c.Tipo switch
        {
            TipoComprobante.NotaCredito => Nc + "CreditNote",
            TipoComprobante.NotaDebito => Nd + "DebitNote",
            _ => Inv + "Invoice",
        };

        var raiz = new XElement(nombreRaiz,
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
                    new XAttribute("listID", c.SujetoADetraccion ? Detracciones.TipoOperacion : Catalogos.TipoOperacionVentaInterna),
                    c.Tipo.Codigo()),
            new XElement(Cbc + "Note",
                new XAttribute("languageLocaleID", "1000"), new XCData(MontoEnLetras.Convertir(c.Total, Monedas.EnLetras(c.Moneda)))),
            c.SujetoADetraccion
                ? new XElement(Cbc + "Note", new XAttribute("languageLocaleID", Detracciones.CodigoLeyenda), Detracciones.Leyenda)
                : null,
            c.EsGratuito
                ? new XElement(Cbc + "Note", new XAttribute("languageLocaleID", Catalogos.CodigoLeyendaGratuita), Catalogos.LeyendaGratuita)
                : null,
            new XElement(Cbc + "DocumentCurrencyCode", moneda),

            esNota ? ReferenciaNota(c) : null,

            Firma(emisor),
            Emisor(emisor),
            Cliente(c),
            c.SujetoADetraccion ? Detraccion(c) : null,
            c.Tipo == TipoComprobante.Factura || c.FormaPago == FormaPago.Credito ? FormaDePago(c, moneda) : null,
            TotalImpuestosDocumento(c, moneda),

            // La nota de débito nombra distinto el mismo bloque de totales.
            new XElement(Cac + (c.Tipo == TipoComprobante.NotaDebito ? "RequestedMonetaryTotal" : "LegalMonetaryTotal"),
                Monto("LineExtensionAmount", c.TotalGravado + c.TotalExonerado + c.TotalInafecto, moneda),
                Monto("TaxInclusiveAmount", c.Total, moneda),
                Monto("PayableAmount", c.Total, moneda)),

            c.Lineas.Select(l => Linea(l, moneda, c.Tipo)));

        return new XDocument(new XDeclaration("1.0", "utf-8", "no"), raiz).Declaration + Environment.NewLine
            + raiz.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Motivo (catálogo 09 en crédito, 10 en débito) y comprobante que la nota modifica.</summary>
    private static IEnumerable<XElement> ReferenciaNota(Comprobante c)
    {
        var (codigo, descripcion) = c switch
        {
            { Tipo: TipoComprobante.NotaCredito, MotivoNota: { } m } => (m.Codigo(), m.Descripcion()),
            { Tipo: TipoComprobante.NotaDebito, MotivoDebito: { } m } => (m.Codigo(), m.Descripcion()),
            _ => (null, null),
        };
        if (c.ReferenciaNumero is null || c.ReferenciaTipo is null || codigo is null)
            throw new InvalidOperationException($"La nota {c.Numero} no indica qué comprobante modifica ni por qué.");

        yield return new XElement(Cac + "DiscrepancyResponse",
            new XElement(Cbc + "ReferenceID", c.ReferenciaNumero),
            new XElement(Cbc + "ResponseCode", codigo),
            new XElement(Cbc + "Description", new XCData(c.SustentoNota ?? descripcion!)));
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

    /// <summary>
    /// Detracción: la cuenta del Banco de la Nación donde el cliente deposita (medio de pago) y el servicio, el
    /// porcentaje y el monto (condición de pago). El monto va siempre en soles.
    /// </summary>
    private static IEnumerable<XElement> Detraccion(Comprobante c)
    {
        yield return new XElement(Cac + "PaymentMeans",
            new XElement(Cbc + "ID", "Detraccion"),
            new XElement(Cbc + "PaymentMeansCode", Detracciones.MedioDePago),
            new XElement(Cac + "PayeeFinancialAccount", new XElement(Cbc + "ID", c.DetraccionCuenta)));
        yield return new XElement(Cac + "PaymentTerms",
            new XElement(Cbc + "ID", "Detraccion"),
            new XElement(Cbc + "PaymentMeansID", c.DetraccionCodigo),
            new XElement(Cbc + "PaymentPercent", c.DetraccionPorcentaje!.Value.ToString("0.00", CultureInfo.InvariantCulture)),
            Monto("Amount", c.DetraccionMonto!.Value, "PEN"));
    }

    /// <summary>
    /// Forma de pago. Al contado basta la palabra. Al crédito va el monto neto pendiente de pago (el total menos la
    /// detracción) y, después, cada cuota con su monto y su fecha de vencimiento.
    /// </summary>
    private static IEnumerable<XElement> FormaDePago(Comprobante c, string moneda)
    {
        if (c.FormaPago == FormaPago.Contado)
        {
            yield return new XElement(Cac + "PaymentTerms",
                new XElement(Cbc + "ID", "FormaPago"),
                new XElement(Cbc + "PaymentMeansID", "Contado"));
            yield break;
        }

        yield return new XElement(Cac + "PaymentTerms",
            new XElement(Cbc + "ID", "FormaPago"),
            new XElement(Cbc + "PaymentMeansID", "Credito"),
            Monto("Amount", c.MontoPendiente, moneda));
        foreach (var cuota in c.Cuotas.OrderBy(q => q.Numero))
            yield return new XElement(Cac + "PaymentTerms",
                new XElement(Cbc + "ID", "FormaPago"),
                new XElement(Cbc + "PaymentMeansID", cuota.Identificador),
                Monto("Amount", cuota.Monto, moneda),
                new XElement(Cbc + "PaymentDueDate", cuota.Vencimiento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Impuestos del documento: un subtotal por tributo presente (IGV, exonerado, inafecto, gratuito). Si no hay
    /// ninguna otra operación, el de IGV va aunque sea cero. El IGV de lo entregado gratis va en su subtotal
    /// pero no en el impuesto total: no se cobra.
    /// </summary>
    private static XElement TotalImpuestosDocumento(Comprobante c, string moneda) =>
        new(Cac + "TaxTotal",
            Monto("TaxAmount", c.TotalIgv, moneda),
            c.TotalGravado > 0 || c.TotalExonerado + c.TotalInafecto + c.TotalGratuito == 0
                ? Subtotal(c.TotalGravado, c.TotalIgv, moneda, Afectacion.Gravado.Tributo())
                : null,
            c.TotalExonerado > 0 ? Subtotal(c.TotalExonerado, 0m, moneda, Afectacion.Exonerado.Tributo()) : null,
            c.TotalInafecto > 0 ? Subtotal(c.TotalInafecto, 0m, moneda, Afectacion.Inafecto.Tributo()) : null,
            c.TotalGratuito > 0 ? Subtotal(c.TotalGratuito, c.IgvGratuito, moneda, Catalogos.TributoGratuito) : null);

    /// <param name="linea">En la línea van la tasa y el código del catálogo 07; en el documento no.</param>
    private static XElement Subtotal(
        decimal baseImponible, decimal impuesto, string moneda, (string Id, string Nombre, string Tipo) tributo,
        (decimal Porcentaje, string Codigo)? linea = null) =>
        new(Cac + "TaxSubtotal",
            Monto("TaxableAmount", baseImponible, moneda),
            Monto("TaxAmount", impuesto, moneda),
            new XElement(Cac + "TaxCategory",
                linea is { } l ? new XElement(Cbc + "Percent", Numero(l.Porcentaje * 100)) : null,
                linea is { } l2 ? new XElement(Cbc + "TaxExemptionReasonCode", l2.Codigo) : null,
                new XElement(Cac + "TaxScheme",
                    new XElement(Cbc + "ID", tributo.Id),
                    new XElement(Cbc + "Name", tributo.Nombre),
                    new XElement(Cbc + "TaxTypeCode", tributo.Tipo))));

    private static XElement Linea(ComprobanteLinea l, string moneda, TipoComprobante tipo)
    {
        var (linea, cantidad) = tipo switch
        {
            TipoComprobante.NotaCredito => ("CreditNoteLine", "CreditedQuantity"),
            TipoComprobante.NotaDebito => ("DebitNoteLine", "DebitedQuantity"),
            _ => ("InvoiceLine", "InvoicedQuantity"),
        };
        var gravado = l.Afectacion == Afectacion.Gravado;
        return new(Cac + linea,
            new XElement(Cbc + "ID", l.Orden),
            new XElement(Cbc + cantidad, new XAttribute("unitCode", l.UnidadMedida), Numero(l.Cantidad)),
            // Gratis: el valor de venta es el referencial, y el precio que se cobra, cero.
            Monto("LineExtensionAmount", l.ValorVenta, moneda),
            new XElement(Cac + "PricingReference",
                new XElement(Cac + "AlternativeConditionPrice",
                    l.Gratuita
                        ? Monto("PriceAmount", l.ValorUnitario, moneda, decimales: 4)
                        : Monto("PriceAmount", l.PrecioUnitario, moneda),
                    // Catálogo 16: 01, precio unitario con IGV; 02, valor referencial de lo entregado gratis.
                    new XElement(Cbc + "PriceTypeCode", l.Gratuita ? Catalogos.PrecioReferencialGratuito : "01"))),
            new XElement(Cac + "TaxTotal",
                Monto("TaxAmount", l.Igv, moneda),
                Subtotal(l.ValorVenta, l.Igv, moneda,
                    l.Gratuita ? Catalogos.TributoGratuito : l.Afectacion.Tributo(),
                    (gravado ? Montos.TasaIgv : 0m, l.CodigoAfectacion))),
            new XElement(Cac + "Item",
                new XElement(Cbc + "Description", new XCData(l.Descripcion)),
                // Un concepto de nota de débito no es un producto del catálogo: no lleva código.
                string.IsNullOrEmpty(l.CodigoProducto)
                    ? null
                    : new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", l.CodigoProducto))),
            new XElement(Cac + "Price", Monto("PriceAmount", l.Gratuita ? 0m : l.ValorUnitario, moneda, decimales: 4)));
    }

    private static XElement Monto(string nombre, decimal valor, string moneda, int decimales = 2) =>
        new(Cbc + nombre, new XAttribute("currencyID", moneda),
            valor.ToString(decimales == 2 ? "0.00" : "0.00##", CultureInfo.InvariantCulture));

    private static string Numero(decimal valor) => valor.ToString("0.####", CultureInfo.InvariantCulture);
}
