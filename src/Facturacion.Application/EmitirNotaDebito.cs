using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>Concepto a cobrar: descripción, cantidad, valor unitario sin IGV y si lleva IGV.</summary>
public sealed record ConceptoNota(string Descripcion, decimal Cantidad, decimal ValorUnitario, Afectacion Afectacion);

/// <summary>
/// Pedido de nota de débito. Sin serie, se usa la primera serie de notas de débito con la letra del
/// comprobante (FD01 para una factura, BD01 para una boleta).
/// </summary>
public sealed record EmitirNotaDebitoSolicitud(
    MotivoNotaDebito Motivo, string Sustento, IReadOnlyList<ConceptoNota> Conceptos, string? Serie = null);

/// <summary>
/// Caso de uso: emitir una nota de débito sobre una factura o boleta aceptada.
/// Bloquea la serie de la nota y el comprobante original: un débito no consume saldo, pero no
/// debe cruzarse con una comunicación de baja del mismo comprobante.
/// </summary>
public sealed class EmitirNotaDebito(
    IFacturacionDbContext db,
    IGeneradorXml generador,
    IFirmadorXml firmador,
    IReloj reloj)
{
    public async Task<Comprobante> EjecutarAsync(int comprobanteId, EmitirNotaDebitoSolicitud solicitud, CancellationToken ct = default)
    {
        var codigoSerie = await SeriesDeNotas.ResolverAsync(db, comprobanteId, TipoComprobante.NotaDebito, solicitud.Serie, ct);
        return await db.ConSerieBloqueadaAsync(codigoSerie, async serie =>
        {
            // El original se bloquea para que una comunicación de baja simultánea vea esta nota (o la nota vea la baja).
            await db.BloquearComprobanteAsync(comprobanteId, ct);
            var original = await db.Comprobantes.SingleOrDefaultAsync(c => c.Id == comprobanteId, ct)
                ?? throw new DomainException($"El comprobante {comprobanteId} no existe.");

            var nota = Comprobante.EmitirNotaDebito(
                serie, original, solicitud.Motivo, solicitud.Sustento, reloj.Hoy,
                (solicitud.Conceptos ?? []).Select(c => (c.Descripcion, c.Cantidad, c.ValorUnitario, c.Afectacion)).ToList());

            var emisor = await db.Emisores.SingleAsync(ct);
            var firmado = firmador.Firmar(generador.Generar(nota, emisor));
            nota.RegistrarFirma(firmado.Xml, firmado.Hash);
            nota.AplicarModoEnvio(emisor.EnvioBoletas);

            db.Comprobantes.Add(nota);
            await db.SaveChangesAsync(ct);
            return nota;
        }, ct);
    }
}

/// <summary>Elige la serie de una nota: la pedida, o la primera de ese tipo con la letra del comprobante.</summary>
internal static class SeriesDeNotas
{
    public static async Task<string> ResolverAsync(
        IFacturacionDbContext db, int comprobanteId, TipoComprobante tipoNota, string? pedida, CancellationToken ct)
    {
        var codigo = pedida?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(codigo)) return codigo;

        var serieOriginal = await db.Comprobantes.Where(c => c.Id == comprobanteId).Select(c => c.Serie).SingleOrDefaultAsync(ct)
            ?? throw new DomainException($"El comprobante {comprobanteId} no existe.");
        var nombre = tipoNota == TipoComprobante.NotaCredito ? "crédito" : "débito";
        return await db.Series
            .Where(s => s.Tipo == tipoNota && s.Codigo.StartsWith(serieOriginal.Substring(0, 1)))
            .OrderBy(s => s.Codigo).Select(s => s.Codigo).FirstOrDefaultAsync(ct)
            ?? throw new DomainException($"No hay una serie de notas de {nombre} para {serieOriginal}.");
    }
}
