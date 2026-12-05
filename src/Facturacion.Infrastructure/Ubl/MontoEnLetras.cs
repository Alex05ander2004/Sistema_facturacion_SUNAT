using System.Globalization;

namespace Facturacion.Infrastructure.Ubl;

/// <summary>
/// Convierte un importe a la leyenda que SUNAT pide en el comprobante (catálogo 52, código 1000):
/// 118.50 → "CIENTO DIECIOCHO CON 50/100 SOLES".
/// </summary>
public static class MontoEnLetras
{
    private static readonly string[] Unidades =
    [
        "", "UNO", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE",
        "DIEZ", "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISEIS", "DIECISIETE",
        "DIECIOCHO", "DIECINUEVE", "VEINTE", "VEINTIUNO", "VEINTIDOS", "VEINTITRES",
        "VEINTICUATRO", "VEINTICINCO", "VEINTISEIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE",
    ];

    private static readonly string[] Decenas =
        ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Centenas =
    [
        "", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS",
        "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS",
    ];

    public static string Convertir(decimal monto, string moneda = "SOLES")
    {
        if (monto < 0) throw new ArgumentOutOfRangeException(nameof(monto));

        monto = Math.Round(monto, 2, MidpointRounding.AwayFromZero);
        var entero = (long)Math.Truncate(monto);
        var centimos = (int)((monto - entero) * 100);

        var letras = entero == 0 ? "CERO" : Numero(entero);
        return $"{letras} CON {centimos.ToString("00", CultureInfo.InvariantCulture)}/100 {moneda}";
    }

    private static string Numero(long n)
    {
        if (n >= 1_000_000)
        {
            var millones = n / 1_000_000;
            var resto = n % 1_000_000;
            var texto = millones == 1 ? "UN MILLON" : $"{Apocopar(Numero(millones))} MILLONES";
            return resto == 0 ? texto : $"{texto} {Numero(resto)}";
        }
        if (n >= 1000)
        {
            var miles = n / 1000;
            var resto = n % 1000;
            var texto = miles == 1 ? "MIL" : $"{Apocopar(Numero(miles))} MIL";
            return resto == 0 ? texto : $"{texto} {Numero(resto)}";
        }
        return HastaMil((int)n);
    }

    private static string HastaMil(int n)
    {
        if (n == 100) return "CIEN";
        var c = n / 100;
        var resto = n % 100;
        var centena = Centenas[c];
        var decena = resto switch
        {
            0 => "",
            < 30 => Unidades[resto],
            _ => resto % 10 == 0 ? Decenas[resto / 10] : $"{Decenas[resto / 10]} Y {Unidades[resto % 10]}",
        };
        return string.Join(' ', new[] { centena, decena }.Where(s => s.Length > 0));
    }

    // "VEINTIUNO MIL" → "VEINTIUN MIL", "UNO MILLONES" no ocurre por el caso especial.
    private static string Apocopar(string texto) =>
        texto.EndsWith("VEINTIUNO") ? texto[..^1] :
        texto.EndsWith(" UNO") ? texto[..^4] + " UN" : texto;
}
