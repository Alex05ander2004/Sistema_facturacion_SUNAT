using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>Consulta el tipo de cambio que SUNAT publica para hoy.</summary>
public interface IFuenteTipoCambio
{
    /// <returns>Null si SUNAT no respondió o respondió algo que no se entiende.</returns>
    Task<TipoCambio?> ConsultarAsync(CancellationToken ct = default);
}

/// <summary>
/// Tipo de cambio que rige un día: el registrado para esa fecha o, si no hay (fines de semana, feriados), el último
/// publicado en los <see cref="TipoCambio.DiasDeVigencia"/> días anteriores. El de hoy se consulta a SUNAT la primera vez
/// que hace falta y queda guardado; si SUNAT no responde, un administrador lo registra a mano.
/// </summary>
public sealed class TiposDeCambio(IFacturacionDbContext db, IFuenteTipoCambio fuente, IReloj reloj)
{
    public async Task<TipoCambio?> ParaAsync(DateOnly fecha, CancellationToken ct = default)
    {
        if (fecha == reloj.Hoy && !await db.TiposCambio.AnyAsync(t => t.Fecha == fecha, ct))
            await ConsultarSunatAsync(ct);

        var desde = fecha.AddDays(-TipoCambio.DiasDeVigencia);
        return await db.TiposCambio.AsNoTracking()
            .Where(t => t.Fecha <= fecha && t.Fecha >= desde)
            .OrderByDescending(t => t.Fecha)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Registra o corrige a mano el tipo de cambio de un día, hasta hoy.</summary>
    public async Task<TipoCambio> RegistrarAsync(DateOnly fecha, decimal compra, decimal venta, CancellationToken ct = default)
    {
        if (fecha > reloj.Hoy)
            throw new DomainException("No se registra el tipo de cambio de un día que todavía no llega.");
        if (await db.TiposCambio.SingleOrDefaultAsync(t => t.Fecha == fecha, ct) is { } existente)
            existente.Cambiar(compra, venta, OrigenTipoCambio.Manual);
        else
            db.TiposCambio.Add(existente = TipoCambio.Crear(fecha, compra, venta, OrigenTipoCambio.Manual));
        await db.SaveChangesAsync(ct);
        return existente;
    }

    private async Task ConsultarSunatAsync(CancellationToken ct)
    {
        // SUNAT publica el del día; si aún no lo hizo, devuelve el último, que se guarda con su propia fecha.
        if (await fuente.ConsultarAsync(ct) is not { } publicado || publicado.Fecha > reloj.Hoy)
            return;
        if (await db.TiposCambio.AnyAsync(t => t.Fecha == publicado.Fecha, ct))
            return;
        db.TiposCambio.Add(publicado);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Otra petición lo guardó al mismo tiempo: vale el suyo.
            db.TiposCambio.Entry(publicado).State = EntityState.Detached;
        }
    }
}
