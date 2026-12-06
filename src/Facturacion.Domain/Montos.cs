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

    /// <summary>Importe con el símbolo de su moneda, para mensajes e impresos: S/ 1,234.50 o US$ 1,234.50.</summary>
    public static string Formato(decimal valor, string moneda) =>
        Monedas.Simbolo(moneda) + " " + valor.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Catálogo 02 de SUNAT (ISO 4217): las monedas que maneja el sistema.</summary>
public static class Monedas
{
    public const string Soles = "PEN";
    public const string Dolares = "USD";

    public static readonly IReadOnlyList<string> Todas = [Soles, Dolares];

    /// <summary>Normaliza el código (mayúsculas, sin espacios; vacío es soles) y falla si no se maneja.</summary>
    public static string Validar(string? moneda)
    {
        var codigo = string.IsNullOrWhiteSpace(moneda) ? Soles : moneda.Trim().ToUpperInvariant();
        return Todas.Contains(codigo)
            ? codigo
            : throw new DomainException($"La moneda {codigo} no se maneja: usa PEN (soles) o USD (dólares).");
    }

    public static string Simbolo(string moneda) => moneda == Dolares ? "US$" : "S/";

    public static string Nombre(string moneda) => moneda == Dolares ? "Dólares americanos" : "Soles";

    /// <summary>Cómo cierra el importe en letras: "... CON 50/100 SOLES".</summary>
    public static string EnLetras(string moneda) => moneda == Dolares ? "DÓLARES AMERICANOS" : "SOLES";
}
