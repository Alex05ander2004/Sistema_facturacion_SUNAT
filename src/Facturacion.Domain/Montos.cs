namespace Facturacion.Domain;

public static class Montos
{
    /// <summary>Tasa del IGV: 16 % de IGV más 2 % de IPM.</summary>
    public const decimal TasaIgv = 0.18m;

    /// <summary>
    /// SUNAT exige montos con dos decimales. Se redondea "hacia arriba" en el punto medio,
    /// como en el redondeo comercial, y no al par más cercano (el valor por defecto de .NET).
    /// </summary>
    public static decimal Redondear(decimal valor) =>
        Math.Round(valor, 2, MidpointRounding.AwayFromZero);

    /// <summary>Importe en soles para los mensajes: S/ 1,234.50.</summary>
    public static string Soles(decimal valor) =>
        "S/ " + valor.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
}
