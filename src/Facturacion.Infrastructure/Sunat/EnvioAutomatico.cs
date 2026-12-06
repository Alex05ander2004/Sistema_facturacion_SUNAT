using Facturacion.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Facturacion.Infrastructure.Sunat;

/// <summary>
/// Cada cierto intervalo envía a SUNAT los comprobantes pendientes, incluidos los que
/// fallaron antes por red o caída del servicio y ya cumplieron su tiempo de espera.
/// También envía las comunicaciones de baja pendientes y consulta los tickets que SUNAT aún procesa.
/// Las boletas que van por resumen diario se informan desde el día siguiente a su emisión: un resumen por fecha.
/// </summary>
public sealed class EnvioAutomatico(
    IServiceScopeFactory scopes, IOptions<OpcionesSunat> opciones, ILogger<EnvioAutomatico> logger)
    : BackgroundService
{
    private const int LotePorRonda = 20;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!opciones.Value.EnvioAutomatico)
        {
            logger.LogInformation("Envío automático a SUNAT desactivado (Sunat:EnvioAutomatico = false).");
            return;
        }

        using var temporizador = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(opciones.Value.IntervaloSegundos, 5)));
        do
        {
            try
            {
                await EnviarPendientesAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Una ronda fallida (por ejemplo, la base caída) no debe detener el servicio.
                logger.LogError(ex, "Falló la ronda de envío automático a SUNAT");
            }
        } while (await temporizador.WaitForNextTickAsync(ct));
    }

    private async Task EnviarPendientesAsync(CancellationToken ct)
    {
        List<int> ids;
        using (var scope = scopes.CreateScope())
            ids = await scope.ServiceProvider.GetRequiredService<EnviarComprobante>().PendientesAsync(LotePorRonda, ct);

        foreach (var id in ids)
        {
            // Un scope por comprobante: cada envío tiene su propio DbContext y su propia transacción.
            using var scope = scopes.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<EnviarComprobante>()
                    .EjecutarAsync(id, soloSiPendiente: true, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo procesar el envío del comprobante {Id}", id);
            }
        }

        List<int> bajas;
        using (var scope = scopes.CreateScope())
            bajas = await scope.ServiceProvider.GetRequiredService<ProcesarBaja>().PendientesAsync(LotePorRonda, ct);

        foreach (var id in bajas)
        {
            using var scope = scopes.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<ProcesarBaja>().EjecutarAsync(id, soloSiVencida: true, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo procesar la comunicación de baja {Id}", id);
            }
        }

        await InformarResumenesAsync(ct);
    }

    private async Task InformarResumenesAsync(CancellationToken ct)
    {
        List<DateOnly> fechas;
        using (var scope = scopes.CreateScope())
            fechas = await scope.ServiceProvider.GetRequiredService<EnviarResumenDiario>().FechasPendientesAsync(ct);

        foreach (var fecha in fechas)
        {
            using var scope = scopes.CreateScope();
            try
            {
                // Solo se crea y firma: el envío va con los demás resúmenes pendientes, justo debajo.
                var resumen = await scope.ServiceProvider.GetRequiredService<EnviarResumenDiario>()
                    .CrearAsync(fecha, incluirErrores: false, ct);
                if (resumen is not null)
                    logger.LogInformation("Resumen diario {Resumen} creado con {Lineas} comprobantes del {Fecha}",
                        resumen.Identificador, resumen.Lineas.Count, fecha);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo crear el resumen diario de las boletas del {Fecha}", fecha);
            }
        }

        List<int> resumenes;
        using (var scope = scopes.CreateScope())
            resumenes = await scope.ServiceProvider.GetRequiredService<ProcesarResumen>().PendientesAsync(LotePorRonda, ct);

        foreach (var id in resumenes)
        {
            using var scope = scopes.CreateScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<ProcesarResumen>().EjecutarAsync(id, soloSiVencido: true, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo procesar el resumen diario {Id}", id);
            }
        }
    }
}
