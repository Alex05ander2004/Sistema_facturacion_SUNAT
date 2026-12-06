using System.Globalization;

namespace Facturacion.Domain;

/// <summary>De dónde salió un tipo de cambio.</summary>
public enum OrigenTipoCambio
{
    /// <summary>El que publica SUNAT para el día (el de la SBS del cierre anterior).</summary>
    Sunat,
    /// <summary>Lo registró un administrador, por ejemplo si SUNAT no respondía.</summary>
    Manual,
}

/// <summary>
/// Tipo de cambio del dólar de un día, en soles. Para los comprobantes se usa el de venta: con él se comparan con los
/// límites en soles (boletas sin documento, detracciones) y se calcula la detracción, que se deposita en soles.
/// </summary>
public sealed class TipoCambio
{
    /// <summary>Si un día no hay publicación (feriados, fines de semana), rige la última de hasta estos días antes.</summary>
    public const int DiasDeVigencia = 7;

    public DateOnly Fecha { get; private set; }
    public decimal Compra { get; private set; }
    public decimal Venta { get; private set; }
    public OrigenTipoCambio Origen { get; private set; }

    private TipoCambio() { }

    /// <summary>Como lo publica SUNAT: tres decimales, con punto.</summary>
    public static string Formato(decimal tipoCambio) => tipoCambio.ToString("0.000", CultureInfo.InvariantCulture);

    public static TipoCambio Crear(DateOnly fecha, decimal compra, decimal venta, OrigenTipoCambio origen)
    {
        var tipo = new TipoCambio { Fecha = fecha, Origen = origen };
        tipo.Cambiar(compra, venta, origen);
        return tipo;
    }

    public void Cambiar(decimal compra, decimal venta, OrigenTipoCambio origen)
    {
        Compra = Validar(compra, "de compra");
        Venta = Validar(venta, "de venta");
        if (Compra > Venta)
            throw new DomainException("El tipo de cambio de compra no puede ser mayor que el de venta.");
        Origen = origen;
    }

    private static decimal Validar(decimal valor, string cual)
    {
        if (valor is <= 0 or >= 100 || decimal.Round(valor, 3) != valor)
            throw new DomainException($"El tipo de cambio {cual} debe ser mayor que cero, con tres decimales como máximo.");
        return valor;
    }

    /// <summary>
    /// Lee el archivo que publica SUNAT: "06/12/2026|3.474|3.478|" (fecha, compra, venta). Null si no tiene esa forma.
    /// </summary>
    public static TipoCambio? DesdeSunat(string texto)
    {
        var partes = texto.Trim().Split('|');
        if (partes.Length < 3
            || !DateOnly.TryParseExact(partes[0], "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            || !decimal.TryParse(partes[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var compra)
            || !decimal.TryParse(partes[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var venta))
            return null;
        try
        {
            return Crear(fecha, compra, venta, OrigenTipoCambio.Sunat);
        }
        catch (DomainException)
        {
            return null;
        }
    }
}
