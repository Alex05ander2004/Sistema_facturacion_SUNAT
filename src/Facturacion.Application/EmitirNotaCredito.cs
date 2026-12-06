using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>Ítem a devolver: número de línea del comprobante original y cantidad.</summary>
public sealed record ItemNota(int Orden, decimal Cantidad);

/// <summary>Descuento de una línea: número de línea del comprobante original e importe con IGV.</summary>
public sealed record DescuentoNota(int Orden, decimal Importe);

/// <summary>
/// Pedido de nota de crédito. Sin serie, se usa la primera serie de notas con la letra del comprobante
/// (FC01 para una factura, BC01 para una boleta). Los ítems solo se envían en devolución por ítem;
/// el importe, en descuento global; los descuentos, en descuento por ítem; las cuotas, en el ajuste de montos y
/// fechas de pago (motivo 13) de una factura al crédito.
/// </summary>
public sealed record EmitirNotaCreditoSolicitud(
    MotivoNotaCredito Motivo, string Sustento, string? Serie = null, IReadOnlyList<ItemNota>? Items = null,
    decimal? Importe = null, IReadOnlyList<DescuentoNota>? Descuentos = null, IReadOnlyList<CuotaSolicitud>? Cuotas = null);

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
        var codigoSerie = await SeriesDeNotas.ResolverAsync(db, comprobanteId, TipoComprobante.NotaCredito, solicitud.Serie, ct);

        return await db.ConSerieBloqueadaAsync(codigoSerie, serie => EmitirAsync(serie, comprobanteId, solicitud, ct), ct);
    }

    private async Task<Comprobante> EmitirAsync(Serie serie, int comprobanteId, EmitirNotaCreditoSolicitud solicitud, CancellationToken ct)
    {
        await db.BloquearComprobanteAsync(comprobanteId, ct);
        var original = await db.Comprobantes.SingleOrDefaultAsync(c => c.Id == comprobanteId, ct)
            ?? throw new DomainException($"El comprobante {comprobanteId} no existe.");
        var previas = await db.Comprobantes.Where(n => n.ReferenciaId == comprobanteId).OrderBy(n => n.Id).ToListAsync(ct);

        var items = (solicitud.Items ?? []).Select(i => (i.Orden, i.Cantidad)).ToList();
        var nota = Comprobante.EmitirNotaCredito(
            serie, original, previas, solicitud.Motivo, solicitud.Sustento, reloj.Hoy, items,
            solicitud.Importe, solicitud.Descuentos?.Select(d => (d.Orden, d.Importe)).ToList(),
            solicitud.Cuotas?.Select(c => (c.Monto, c.Vencimiento)).ToList());

        var emisor = await db.Emisores.SingleAsync(ct);
        var firmado = firmador.Firmar(generador.Generar(nota, emisor));
        nota.RegistrarFirma(firmado.Xml, firmado.Hash);
        nota.AplicarModoEnvio(emisor.EnvioBoletas);

        db.Comprobantes.Add(nota);
        await db.SaveChangesAsync(ct);
        return nota;
    }
}
