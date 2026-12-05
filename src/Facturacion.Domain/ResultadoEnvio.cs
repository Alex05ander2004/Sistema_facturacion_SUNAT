using System.Globalization;

namespace Facturacion.Domain;

public enum TipoResultadoEnvio
{
    /// <summary>SUNAT aceptó el comprobante (con o sin observaciones).</summary>
    Aceptado,
    /// <summary>SUNAT lo recibió y lo rechazó (códigos 2000–3999). El número queda usado.</summary>
    Rechazado,
    /// <summary>SUNAT no lo recibió por un error del documento o del envío (códigos 0200–1999). Reintentar no sirve.</summary>
    Error,
    /// <summary>No hubo respuesta útil: red, caída del servicio o errores 0100–0199. Se reintenta más tarde.</summary>
    FalloTemporal,
}

/// <summary>
/// Lo que respondió SUNAT a un envío, ya clasificado. Los rangos de códigos siguen
/// el catálogo de errores de SUNAT:
/// 0100–1999 excepciones (el comprobante no fue recibido), 2000–3999 rechazo,
/// 4000 en adelante observaciones (el comprobante es válido).
/// </summary>
public sealed record ResultadoEnvio(
    TipoResultadoEnvio Tipo,
    string? Codigo,
    string Descripcion,
    IReadOnlyList<string> Observaciones,
    byte[]? Cdr)
{
    /// <summary>Número del comprobante al que se refiere el CDR (cbc:ReferenceID), si vino uno.</summary>
    public string? Referencia { get; init; }

    /// <summary>Respuesta con CDR: SUNAT procesó el comprobante.</summary>
    public static ResultadoEnvio DesdeCdr(string codigo, string descripcion, IReadOnlyList<string> observaciones, byte[] cdr)
    {
        var tipo = Numero(codigo) is >= 2000 and < 4000 ? TipoResultadoEnvio.Rechazado : TipoResultadoEnvio.Aceptado;
        return new ResultadoEnvio(tipo, codigo, descripcion, observaciones, cdr);
    }

    /// <summary>SOAP Fault de SUNAT: el código viene en faultcode o faultstring.</summary>
    public static ResultadoEnvio DesdeFalla(string? codigo, string descripcion)
    {
        var tipo = Numero(codigo) switch
        {
            null => TipoResultadoEnvio.FalloTemporal,
            < 200 => TipoResultadoEnvio.FalloTemporal,
            < 2000 => TipoResultadoEnvio.Error,
            < 4000 => TipoResultadoEnvio.Rechazado,
            _ => TipoResultadoEnvio.Aceptado,
        };
        return new ResultadoEnvio(tipo, codigo, descripcion, [], null);
    }

    /// <summary>No se pudo hablar con SUNAT (red, timeout, respuesta ilegible).</summary>
    public static ResultadoEnvio SinRespuesta(string motivo) =>
        new(TipoResultadoEnvio.FalloTemporal, null, motivo, [], null);

    private static int? Numero(string? codigo) =>
        int.TryParse(codigo, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
}
