using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>Ítem a devolver: número de línea del comprobante original y cantidad.</summary>
public sealed record ItemNota(int Orden, decimal Cantidad);

/// <summary>
/// Pedido de nota de crédito. Sin serie, se usa la primera serie de notas con la letra del comprobante
/// (FC01 para una factura, BC01 para una boleta). Los ítems solo se envían en devolución por ítem.
/// </summary>
public sealed record EmitirNotaCreditoSolicitud(
    MotivoNotaCredito Motivo, string Sustento, string? Serie = null, IReadOnlyList<ItemNota>? Items = null);

/// <summary>
/// Caso de uso: emitir una nota de crédito sobre una factura o boleta aceptada.
/// Bloquea la serie de la nota (para el correlativo) y el comprobante original (para que dos notas
/// simultáneas no devuelvan dos veces lo mismo), y firma la nota en la misma transacción.
/// </summary>
public sealed class EmitirNotaCredito(
    IFacturacionDbContext db,
    IGeneradorXml generador,
    IFirmadorXml firmador,
    IReloj reloj)
{
    public async Task<Comprobante> EjecutarAsync(int comprobanteId, EmitirNotaCreditoSolicitud solicitud, CancellationToken ct = default)
    {
        var codigoSerie = solicitud.Serie?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(codigoSerie))
        {
            var serieOriginal = await db.Comprobantes.Where(c => c.Id == comprobanteId).Select(c => c.Serie).SingleOrDefaultAsync(ct)
                ?? throw new DomainException($"El comprobante {comprobanteId} no existe.");
            codigoSerie = await db.Series
                .Where(s => s.Tipo == TipoComprobante.NotaCredito && s.Codigo.StartsWith(serieOriginal.Substring(0, 1)))
                .OrderBy(s => s.Codigo).Select(s => s.Codigo).FirstOrDefaultAsync(ct)
                ?? throw new DomainException($"No hay una serie de notas de crédito para {serieOriginal}.");
        }

        return await db.ConSerieBloqueadaAsync(codigoSerie, serie => EmitirAsync(serie, comprobanteId, solicitud, ct), ct);
    }

    private async Task<Comprobante> EmitirAsync(Serie serie, int comprobanteId, EmitirNotaCreditoSolicitud solicitud, CancellationToken ct)
    {
        await db.BloquearComprobanteAsync(comprobanteId, ct);
        var original = await db.Comprobantes.SingleOrDefaultAsync(c => c.Id == comprobanteId, ct)
            ?? throw new DomainException($"El comprobante {comprobanteId} no existe.");
        var previas = await db.Comprobantes.Where(n => n.ReferenciaId == comprobanteId).ToListAsync(ct);

        var items = (solicitud.Items ?? []).Select(i => (i.Orden, i.Cantidad)).ToList();
        var nota = Comprobante.EmitirNotaCredito(
            serie, original, previas, solicitud.Motivo, solicitud.Sustento, reloj.Hoy, items);

        var emisor = await db.Emisores.SingleAsync(ct);
        var firmado = firmador.Firmar(generador.Generar(nota, emisor));
        nota.RegistrarFirma(firmado.Xml, firmado.Hash);

        db.Comprobantes.Add(nota);
        await db.SaveChangesAsync(ct);
        return nota;
    }
}
