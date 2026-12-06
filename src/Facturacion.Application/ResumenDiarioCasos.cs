using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>
/// Numeración RC-AAAAMMDD-N: la comparten los resúmenes que informan boletas y los que las dan de baja.
/// Llamar con <see cref="IFacturacionDbContext.BloquearBajasDelDiaAsync"/> ya tomado para el medio RC.
/// </summary>
internal static class NumeracionResumen
{
    public static async Task<int> SiguienteAsync(IFacturacionDbContext db, DateOnly hoy, CancellationToken ct)
    {
        var bajas = await db.Bajas.Where(b => b.Fecha == hoy && b.Medio == MedioBaja.ResumenDiario)
            .MaxAsync(b => (int?)b.Correlativo, ct) ?? 0;
        var resumenes = await db.Resumenes.Where(r => r.Fecha == hoy).MaxAsync(r => (int?)r.Correlativo, ct) ?? 0;
        return Math.Max(bajas, resumenes) + 1;
    }
}

/// <summary>
/// Caso de uso: informar a SUNAT, en un resumen diario, las boletas y notas por resumen de una fecha de emisión.
/// Crea y firma el resumen con esos comprobantes bloqueados, lo envía y, si SUNAT resuelve el ticket enseguida,
/// deja la respuesta definitiva. El envío automático lo usa cada día para las fechas anteriores; la web, para
/// enviar el de hoy cuando se quiera (por ejemplo, al cerrar caja).
/// </summary>
public sealed class EnviarResumenDiario(
    IFacturacionDbContext db,
    IGeneradorXmlBaja generador,
    IFirmadorXml firmador,
    ProcesarResumen procesar,
    IReloj reloj)
{
    /// <summary>Espera antes de la primera consulta del ticket.</summary>
    public static TimeSpan EsperaPrimeraConsulta { get; set; } = TimeSpan.FromSeconds(2);

    /// <param name="incluirErrores">
    /// También vuelve a informar los que quedaron en Error tras un resumen fallido. El envío manual lo hace;
    /// el automático no, para no repetir cada día un resumen que SUNAT rechaza.
    /// </param>
    public async Task<ResumenDiario> EjecutarAsync(DateOnly fechaEmision, bool incluirErrores = true, CancellationToken ct = default)
    {
        var resumen = await CrearAsync(fechaEmision, incluirErrores, ct)
            ?? throw new DomainException(
                $"No hay boletas del {fechaEmision:dd/MM/yyyy} por informar: ya van en un resumen o se envían una por una.");

        resumen = await procesar.EjecutarAsync(resumen.Id, soloSiVencido: false, ct);
        if (resumen.Estado == EstadoBaja.EnProceso)
        {
            if (EsperaPrimeraConsulta > TimeSpan.Zero) await Task.Delay(EsperaPrimeraConsulta, ct);
            resumen = await procesar.EjecutarAsync(resumen.Id, soloSiVencido: false, ct);
        }
        return resumen;
    }

    /// <summary>Crea y firma el resumen, sin enviarlo. Nulo si no hay nada por informar de esa fecha.</summary>
    public Task<ResumenDiario?> CrearAsync(DateOnly fechaEmision, bool incluirErrores, CancellationToken ct = default) =>
        db.EnTransaccionAsync(async () =>
        {
            var hoy = reloj.Hoy;
            if (fechaEmision > hoy)
                throw new DomainException("No se informan boletas con fecha futura.");

            var ids = await PorInformar(fechaEmision, incluirErrores)
                .OrderBy(c => c.Id).Select(c => c.Id).Take(ResumenDiario.MaximoLineas).ToListAsync(ct);
            if (ids.Count == 0) return null;

            // Se bloquean en orden de id, como cualquier otro proceso, y se releen ya bloqueados:
            // si otro resumen tomó alguno entretanto, queda fuera de este.
            foreach (var id in ids)
                await db.BloquearComprobanteAsync(id, ct);
            var comprobantes = (await db.Comprobantes.Where(c => ids.Contains(c.Id)).ToListAsync(ct))
                .Where(c => c.PorInformarEnResumen && (incluirErrores || c.Estado == EstadoSunat.Pendiente))
                .ToList();
            if (comprobantes.Count == 0) return null;

            await db.BloquearBajasDelDiaAsync(hoy, MedioBaja.ResumenDiario, ct);
            var correlativo = await NumeracionResumen.SiguienteAsync(db, hoy, ct);

            var resumen = ResumenDiario.Crear(comprobantes, hoy, correlativo);
            var emisor = await db.Emisores.SingleAsync(ct);
            resumen.RegistrarFirma(firmador.Firmar(generador.Generar(resumen, comprobantes, emisor)).Xml);

            db.Resumenes.Add(resumen);
            await db.SaveChangesAsync(ct);
            return resumen;
        }, ct);

    /// <summary>Fechas anteriores a hoy con boletas pendientes de informar, la más antigua primero.</summary>
    public Task<List<DateOnly>> FechasPendientesAsync(CancellationToken ct = default)
    {
        var hoy = reloj.Hoy;
        return db.Comprobantes
            .Where(c => c.PorResumen && !c.ResumenEnCurso && c.Estado == EstadoSunat.Pendiente && c.FechaEmision < hoy)
            .Select(c => c.FechaEmision).Distinct().OrderBy(f => f).ToListAsync(ct);
    }

    private IQueryable<Comprobante> PorInformar(DateOnly fechaEmision, bool incluirErrores) =>
        db.Comprobantes.Where(c => c.PorResumen && !c.ResumenEnCurso && c.FechaEmision == fechaEmision
            && (c.Estado == EstadoSunat.Pendiente || (incluirErrores && c.Estado == EstadoSunat.Error)));
}

/// <summary>
/// Caso de uso: avanzar un resumen diario un paso. Si está pendiente, lo envía (sendSummary); si espera
/// respuesta, consulta su ticket (getStatus). El resumen y sus comprobantes quedan bloqueados durante el paso.
/// </summary>
public sealed class ProcesarResumen(IFacturacionDbContext db, IClienteSunat sunat, IReloj reloj)
{
    public Task<ResumenDiario> EjecutarAsync(int resumenId, bool soloSiVencido = false, CancellationToken ct = default) =>
        db.EnTransaccionAsync(async () =>
        {
            await db.BloquearResumenAsync(resumenId, ct);
            var resumen = await db.Resumenes.SingleOrDefaultAsync(r => r.Id == resumenId, ct)
                ?? throw new DomainException($"El resumen diario {resumenId} no existe.");
            var ahora = reloj.Ahora;
            if (soloSiVencido && (!resumen.EnCurso || resumen.ProximoIntento > ahora))
                return resumen;
            if (!resumen.EnCurso)
                throw new DomainException($"El resumen {resumen.Identificador} ya tiene respuesta definitiva de SUNAT ({resumen.Estado}).");

            var ids = resumen.Lineas.Select(l => l.ComprobanteId).Order().ToList();
            foreach (var id in ids)
                await db.BloquearComprobanteAsync(id, ct);
            var comprobantes = await db.Comprobantes.Where(c => ids.Contains(c.Id)).ToListAsync(ct);

            if (resumen.Estado == EstadoBaja.Pendiente)
            {
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync(ct);
                var r = await sunat.EnviarResumenAsync(resumen.NombreArchivo(ruc), resumen.XmlFirmado!, ct);
                resumen.RegistrarEnvio(r.Ticket, r.Falla, comprobantes, ahora);
            }
            else
            {
                resumen.RegistrarEstado(await sunat.ConsultarTicketAsync(resumen.Ticket!, ct), comprobantes, ahora);
            }

            await db.SaveChangesAsync(ct);
            return resumen;
        }, ct);

    /// <summary>Resúmenes por enviar o por consultar cuyo próximo intento ya venció, los más antiguos primero.</summary>
    public Task<List<int>> PendientesAsync(int maximo, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora;
        return db.Resumenes
            .Where(r => (r.Estado == EstadoBaja.Pendiente || r.Estado == EstadoBaja.EnProceso)
                        && (r.ProximoIntento == null || r.ProximoIntento <= ahora))
            .OrderBy(r => r.Id)
            .Select(r => r.Id)
            .Take(maximo)
            .ToListAsync(ct);
    }
}
