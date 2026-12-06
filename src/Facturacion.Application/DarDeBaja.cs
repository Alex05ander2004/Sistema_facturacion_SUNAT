using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

public sealed record DarDeBajaSolicitud(string Motivo);

/// <summary>
/// Caso de uso: dar de baja ante SUNAT un comprobante aceptado: una factura o su nota con una comunicación
/// de baja (RA); una boleta o su nota con un resumen diario (RC) en estado 3.
/// Crea y firma la comunicación con el comprobante bloqueado, así ninguna nota se emite a la vez,
/// y luego la envía. SUNAT responde con un ticket; si ya terminó de procesarlo, en la misma llamada
/// queda la respuesta definitiva. Si no, el envío automático (o una consulta manual) la completa.
/// </summary>
public sealed class DarDeBaja(
    IFacturacionDbContext db,
    IGeneradorXmlBaja generador,
    IFirmadorXml firmador,
    ProcesarBaja procesar,
    IReloj reloj)
{
    /// <summary>Espera antes de la primera consulta del ticket: SUNAT suele resolver una baja en segundos.</summary>
    public static TimeSpan EsperaPrimeraConsulta { get; set; } = TimeSpan.FromSeconds(2);

    public async Task<ComunicacionBaja> EjecutarAsync(int comprobanteId, DarDeBajaSolicitud solicitud, CancellationToken ct = default)
    {
        var baja = await CrearAsync(comprobanteId, solicitud, ct);

        baja = await procesar.EjecutarAsync(baja.Id, soloSiVencida: false, ct);
        if (baja.Estado == EstadoBaja.EnProceso)
        {
            if (EsperaPrimeraConsulta > TimeSpan.Zero) await Task.Delay(EsperaPrimeraConsulta, ct);
            baja = await procesar.EjecutarAsync(baja.Id, soloSiVencida: false, ct);
        }
        return baja;
    }

    private Task<ComunicacionBaja> CrearAsync(int comprobanteId, DarDeBajaSolicitud solicitud, CancellationToken ct) =>
        db.ConComprobanteBloqueadoAsync(comprobanteId, async comprobante =>
        {
            var notas = await db.Comprobantes.Where(n => n.ReferenciaId == comprobanteId).ToListAsync(ct);
            var hoy = reloj.Hoy;
            // RA y RC llevan numeraciones separadas: cada una empieza en 1 cada día. La RC la comparten
            // con los resúmenes que informan boletas.
            var medio = ComunicacionBaja.MedioPara(comprobante);
            await db.BloquearBajasDelDiaAsync(hoy, medio, ct);
            var siguiente = medio == MedioBaja.ResumenDiario
                ? await NumeracionResumen.SiguienteAsync(db, hoy, ct)
                : (await db.Bajas.Where(b => b.Fecha == hoy && b.Medio == medio).MaxAsync(b => (int?)b.Correlativo, ct) ?? 0) + 1;

            var baja = ComunicacionBaja.Crear(comprobante, notas, solicitud.Motivo, hoy, siguiente);

            var emisor = await db.Emisores.SingleAsync(ct);
            baja.RegistrarFirma(firmador.Firmar(generador.Generar(baja, comprobante, emisor)).Xml);

            db.Bajas.Add(baja);
            await db.SaveChangesAsync(ct);
            return baja;
        }, ct);
}

/// <summary>
/// Caso de uso: avanzar una comunicación de baja un paso. Si está pendiente, la envía (sendSummary);
/// si espera respuesta, consulta su ticket (getStatus). El comprobante queda bloqueado durante el paso,
/// así el envío manual y el automático nunca se pisan.
/// </summary>
public sealed class ProcesarBaja(IFacturacionDbContext db, IClienteSunat sunat, IReloj reloj)
{
    /// <param name="soloSiVencida">
    /// Para el envío automático: no hace nada si la comunicación ya terminó o su próximo intento no venció.
    /// Si es false y ya terminó, avisa con una <see cref="DomainException"/>.
    /// </param>
    public async Task<ComunicacionBaja> EjecutarAsync(int bajaId, bool soloSiVencida = false, CancellationToken ct = default)
    {
        var comprobanteId = await db.Bajas.Where(b => b.Id == bajaId).Select(b => (int?)b.ComprobanteId).SingleOrDefaultAsync(ct)
            ?? throw new DomainException($"La comunicación de baja {bajaId} no existe.");

        return await db.ConComprobanteBloqueadoAsync(comprobanteId, async comprobante =>
        {
            var baja = await db.Bajas.SingleAsync(b => b.Id == bajaId, ct);
            var ahora = reloj.Ahora;
            if (soloSiVencida && (!baja.EnCurso || baja.ProximoIntento > ahora))
                return baja;
            if (!baja.EnCurso)
                throw new DomainException($"La comunicación {baja.Identificador} ya tiene respuesta definitiva de SUNAT ({baja.Estado}).");

            if (baja.Estado == EstadoBaja.Pendiente)
            {
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync(ct);
                var r = await sunat.EnviarResumenAsync(baja.NombreArchivo(ruc), baja.XmlFirmado!, ct);
                baja.RegistrarEnvio(r.Ticket, r.Falla, comprobante, ahora);
            }
            else
            {
                baja.RegistrarEstado(await sunat.ConsultarTicketAsync(baja.Ticket!, ct), comprobante, ahora);
            }

            await db.SaveChangesAsync(ct);
            return baja;
        }, ct);
    }

    /// <summary>Comunicaciones por enviar o por consultar cuyo próximo intento ya venció, las más antiguas primero.</summary>
    public Task<List<int>> PendientesAsync(int maximo, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora;
        return db.Bajas
            .Where(b => (b.Estado == EstadoBaja.Pendiente || b.Estado == EstadoBaja.EnProceso)
                        && (b.ProximoIntento == null || b.ProximoIntento <= ahora))
            .OrderBy(b => b.Id)
            .Select(b => b.Id)
            .Take(maximo)
            .ToListAsync(ct);
    }
}
