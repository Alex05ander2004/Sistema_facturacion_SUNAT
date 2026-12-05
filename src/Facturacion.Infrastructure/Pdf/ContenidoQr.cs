using System.Globalization;
using Facturacion.Domain;

namespace Facturacion.Infrastructure.Pdf;

/// <summary>
/// Texto del código QR de la representación impresa, en el orden que fija SUNAT y separado por "|":
/// RUC emisor | tipo de comprobante | serie | número | IGV | total | fecha de emisión |
/// tipo de documento del adquirente | número de documento del adquirente | valor resumen (hash de la firma) |
/// </summary>
public static class ContenidoQr
{
    public static string Generar(Comprobante c, string rucEmisor)
    {
        var inv = CultureInfo.InvariantCulture;
        string[] campos =
        [
            rucEmisor,
            c.Tipo.Codigo(),
            c.Serie,
            c.Correlativo.ToString(inv),
            c.TotalIgv.ToString("0.00", inv),
            c.Total.ToString("0.00", inv),
            c.FechaEmision.ToString("yyyy-MM-dd", inv),
            c.ClienteTipoDocumento.Codigo(),
            c.ClienteNumeroDocumento,
            c.HashFirma ?? "",
        ];
        return string.Join('|', campos) + "|";
    }
}
