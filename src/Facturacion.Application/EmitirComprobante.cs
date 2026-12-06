using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

public sealed record ItemSolicitud(int ProductoId, decimal Cantidad);

public sealed record CuotaSolicitud(decimal Monto, DateOnly Vencimiento);

/// <param name="Detraccion">Código del servicio sujeto a detracción (catálogo 54), solo en facturas de más de S/ 700.</param>
/// <param name="Cuotas">Si trae cuotas, la factura es al crédito; sin ellas, al contado. Suman el total menos la detracción.</param>
public sealed record EmitirComprobanteSolicitud(
    string Serie, int ClienteId, IReadOnlyList<ItemSolicitud> Items, string? Detraccion = null,
    IReadOnlyList<CuotaSolicitud>? Cuotas = null);

/// <summary>
/// Caso de uso: emitir una factura o boleta.
/// Toma el siguiente correlativo de la serie, calcula montos, genera el XML UBL,
/// lo firma y guarda todo en una sola transacción.
/// </summary>
public sealed class EmitirComprobante(
    IFacturacionDbContext db,
    IGeneradorXml generador,
    IFirmadorXml firmador,
    IReloj reloj)
{
    public Task<Comprobante> EjecutarAsync(EmitirComprobanteSolicitud solicitud, CancellationToken ct = default)
    {
        var codigoSerie = solicitud.Serie.Trim().ToUpperInvariant();
        return db.ConSerieBloqueadaAsync(codigoSerie, serie => EmitirAsync(serie, solicitud, ct), ct);
    }

    private async Task<Comprobante> EmitirAsync(Serie serie, EmitirComprobanteSolicitud solicitud, CancellationToken ct)
    {
        var cliente = await db.Clientes.FindAsync([solicitud.ClienteId], ct)
            ?? throw new DomainException($"El cliente {solicitud.ClienteId} no existe.");

        var ids = solicitud.Items.Select(i => i.ProductoId).Distinct().ToList();
        var productos = await db.Productos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var items = solicitud.Items
            .Select(i => productos.TryGetValue(i.ProductoId, out var p)
                ? (p, i.Cantidad)
                : throw new DomainException($"El producto {i.ProductoId} no existe."))
            .ToList();

        var emisor = await db.Emisores.SingleAsync(ct);

        var comprobante = Comprobante.Emitir(serie, cliente, reloj.Hoy, items);
        if (!string.IsNullOrWhiteSpace(solicitud.Detraccion))
            comprobante.SujetarADetraccion(solicitud.Detraccion, emisor.CuentaDetracciones);
        if (solicitud.Cuotas is { Count: > 0 } cuotas)
            comprobante.VenderAlCredito(cuotas.Select(c => (c.Monto, c.Vencimiento)).ToList());
        var firmado = firmador.Firmar(generador.Generar(comprobante, emisor));
        comprobante.RegistrarFirma(firmado.Xml, firmado.Hash);
        comprobante.AplicarModoEnvio(emisor.EnvioBoletas);

        db.Comprobantes.Add(comprobante);
        await db.SaveChangesAsync(ct);
        return comprobante;
    }
}
