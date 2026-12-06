using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.Extensions.Logging;

namespace Facturacion.Infrastructure.Sunat;

/// <summary>
/// Lee el tipo de cambio que SUNAT publica en un archivo de texto público ("06/12/2026|3.474|3.478|"), sin clave ni
/// token. Si SUNAT no responde, devuelve null y el tipo de cambio se registra a mano.
/// </summary>
public sealed class FuenteTipoCambioSunat(HttpClient http, ILogger<FuenteTipoCambioSunat> logger) : IFuenteTipoCambio
{
    public const string Url = "https://www.sunat.gob.pe/a/txt/tipoCambio.txt";

    public async Task<TipoCambio?> ConsultarAsync(CancellationToken ct = default)
    {
        try
        {
            var texto = await http.GetStringAsync("", ct);
            var tipo = TipoCambio.DesdeSunat(texto);
            if (tipo is null)
                logger.LogWarning("SUNAT devolvió un tipo de cambio que no se entiende: {Texto}", texto.Length > 100 ? texto[..100] : texto);
            return tipo;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("No se pudo consultar el tipo de cambio de SUNAT: {Mensaje}", e.Message);
            return null;
        }
    }
}
