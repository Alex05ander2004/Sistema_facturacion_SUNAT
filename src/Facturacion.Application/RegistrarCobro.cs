using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>
/// Caso de uso: registrar o deshacer el cobro de una cuota. La cuota es de la factura o de la nota de ajuste
/// (motivo 13) que fijó el cronograma vigente; solo se cobra una cuota de ese cronograma y con saldo.
/// SUNAT no se entera de los cobros.
/// </summary>
public sealed class RegistrarCobro(IFacturacionDbContext db, IReloj reloj)
{
    /// <returns>La factura, para mostrar su cronograma; null si el comprobante no existe.</returns>
    public async Task<Comprobante?> CobrarAsync(int comprobanteId, int numero, DateOnly? fecha, CancellationToken ct = default)
    {
        if (await CargarAsync(comprobanteId, ct) is not var (documento, factura, cronograma))
            return null;

        var dia = fecha ?? reloj.Hoy;
        if (dia > reloj.Hoy)
            throw new DomainException("La fecha de cobro no puede ser posterior a hoy.");

        var fila = cronograma.FirstOrDefault(q => q.Documento == documento && q.Cuota.Numero == numero);
        if (fila is null && documento.EstaVigente && documento.Cuotas.Any(q => q.Numero == numero))
            throw new DomainException(
                $"La cuota {numero} de {documento.Numero} ya no rige: la reemplazó el ajuste de cuotas {Vigente(cronograma)?.Numero}.");
        if (fila is { Cobrada: false, PorCobrar: 0 })
            throw new DomainException($"La cuota {numero} de {documento.Numero} no tiene saldo: la cubrió una nota de crédito.");

        documento.CobrarCuota(numero, dia);
        await db.SaveChangesAsync(ct);
        return factura;
    }

    public async Task<Comprobante?> AnularAsync(int comprobanteId, int numero, CancellationToken ct = default)
    {
        if (await CargarAsync(comprobanteId, ct) is not var (documento, factura, cronograma))
            return null;

        var vigente = Vigente(cronograma);
        if (vigente is not null && documento != vigente && documento.Cuotas.Any(q => q.Numero == numero && q.Cobrada))
            throw new DomainException(
                $"Ese cobro es anterior al ajuste de cuotas {vigente.Numero}, que ya lo descontó: no se puede deshacer.");

        documento.AnularCobroCuota(numero);
        await db.SaveChangesAsync(ct);
        return factura;
    }

    /// <summary>El documento cuyas cuotas rigen: la factura o el último ajuste vigente.</summary>
    private static Comprobante? Vigente(IReadOnlyList<CuotaDelCronograma> cronograma) => cronograma.LastOrDefault()?.Documento;

    private async Task<(Comprobante Documento, Comprobante Factura, IReadOnlyList<CuotaDelCronograma> Cronograma)?> CargarAsync(
        int id, CancellationToken ct)
    {
        var documento = await db.Comprobantes.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (documento is null)
            return null;
        var factura = documento.Tipo == TipoComprobante.NotaCredito && documento.ReferenciaId is { } referencia
            ? await db.Comprobantes.SingleAsync(c => c.Id == referencia, ct)
            : documento;
        var notas = await db.Comprobantes.Where(n => n.ReferenciaId == factura.Id).OrderBy(n => n.Id).ToListAsync(ct);
        return (documento, factura, Cobranza.Cronograma(factura, notas));
    }
}
