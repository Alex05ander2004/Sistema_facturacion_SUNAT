using System.ComponentModel.DataAnnotations;
using System.Text;
using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Api;

public sealed record ClienteNuevo(TipoDocumentoIdentidad TipoDocumento, string NumeroDocumento, string RazonSocial, string? Direccion);

public sealed record ProductoNuevo(string Codigo, string Descripcion, string UnidadMedida, [property: Range(0.0001, 999999)] decimal ValorUnitario);

public sealed record ComprobanteResumen(
    int Id, TipoComprobante Tipo, string Numero, DateOnly FechaEmision,
    string Cliente, decimal Total, EstadoSunat Estado);

public sealed record LineaDetalle(
    int Orden, string Codigo, string Descripcion, string UnidadMedida, decimal Cantidad,
    decimal ValorUnitario, decimal PrecioUnitario, decimal ValorVenta, decimal Igv);

public sealed record ComprobanteDetalle(
    int Id, TipoComprobante Tipo, string Numero, DateOnly FechaEmision, string Moneda,
    TipoDocumentoIdentidad ClienteTipoDocumento, string ClienteNumeroDocumento, string ClienteRazonSocial,
    decimal TotalGravado, decimal TotalIgv, decimal Total, EstadoSunat Estado, string? HashFirma,
    RespuestaSunat Sunat, IReadOnlyList<LineaDetalle> Lineas)
{
    public static ComprobanteDetalle Desde(Comprobante c) => new(
        c.Id, c.Tipo, c.Numero, c.FechaEmision, c.Moneda,
        c.ClienteTipoDocumento, c.ClienteNumeroDocumento, c.ClienteRazonSocial,
        c.TotalGravado, c.TotalIgv, c.Total, c.Estado, c.HashFirma,
        new RespuestaSunat(c.CodigoRespuestaSunat, c.DescripcionRespuestaSunat,
            c.ObservacionesSunat?.Split('\n') ?? [], c.Cdr is not null,
            c.IntentosEnvio, c.ProximoIntento, c.FechaRespuestaSunat),
        c.Lineas.Select(l => new LineaDetalle(
            l.Orden, l.CodigoProducto, l.Descripcion, l.UnidadMedida, l.Cantidad,
            l.ValorUnitario, l.PrecioUnitario, l.ValorVenta, l.Igv)).ToList());
}

public sealed record RespuestaSunat(
    string? Codigo, string? Descripcion, IReadOnlyList<string> Observaciones, bool TieneCdr,
    int Intentos, DateTimeOffset? ProximoIntento, DateTimeOffset? FechaRespuesta);

public sealed record RespuestaConsultaCdr(bool Actualizado, string? Codigo, string Mensaje, ComprobanteDetalle Comprobante);

public static class Endpoints
{
    public static void MapCatalogos(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Catálogos");

        api.MapGet("/emisor", async (FacturacionDbContext db) => await db.Emisores.AsNoTracking().SingleAsync())
            .AllowAnonymous() // Son los datos impresos en cada comprobante; la pantalla de ingreso los muestra.
            .WithSummary("Datos de la empresa emisora");

        api.MapGet("/series", async (FacturacionDbContext db) =>
                await db.Series.AsNoTracking().OrderBy(s => s.Codigo)
                    .Select(s => new { s.Codigo, s.Tipo, s.UltimoCorrelativo }).ToListAsync())
            .WithSummary("Series disponibles y su último número emitido");

        api.MapGet("/clientes", async (FacturacionDbContext db) =>
                await db.Clientes.AsNoTracking().OrderBy(c => c.RazonSocial).ToListAsync())
            .WithSummary("Lista de clientes");

        api.MapPost("/clientes", async (ClienteNuevo nuevo, FacturacionDbContext db) =>
            {
                var cliente = Cliente.Crear(nuevo.TipoDocumento, nuevo.NumeroDocumento, nuevo.RazonSocial, nuevo.Direccion);
                var existe = cliente.TipoDocumento != TipoDocumentoIdentidad.SinDocumento && await db.Clientes.AnyAsync(c =>
                    c.TipoDocumento == cliente.TipoDocumento && c.NumeroDocumento == cliente.NumeroDocumento);
                if (existe)
                    throw new DomainException($"Ya existe un cliente con el documento {cliente.NumeroDocumento}.");

                db.Clientes.Add(cliente);
                await db.SaveChangesAsync();
                return Results.Created($"/api/clientes/{cliente.Id}", cliente);
            })
            .WithSummary("Registrar un cliente");

        api.MapGet("/productos", async (FacturacionDbContext db) =>
                await db.Productos.AsNoTracking().OrderBy(p => p.Codigo)
                    .Select(p => new { p.Id, p.Codigo, p.Descripcion, p.UnidadMedida, p.ValorUnitario, p.PrecioUnitario })
                    .ToListAsync())
            .WithSummary("Lista de productos, con precio con y sin IGV");

        api.MapPost("/productos", async (ProductoNuevo nuevo, FacturacionDbContext db) =>
            {
                var producto = Producto.Crear(nuevo.Codigo, nuevo.Descripcion, nuevo.UnidadMedida, nuevo.ValorUnitario);
                if (await db.Productos.AnyAsync(p => p.Codigo == producto.Codigo))
                    throw new DomainException($"Ya existe un producto con el código {producto.Codigo}.");

                db.Productos.Add(producto);
                await db.SaveChangesAsync();
                return Results.Created($"/api/productos/{producto.Id}", producto);
            })
            .WithSummary("Registrar un producto (valor unitario sin IGV)");
    }

    public static void MapComprobantes(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/comprobantes").WithTags("Comprobantes");

        api.MapPost("/", async (EmitirComprobanteSolicitud solicitud, EmitirComprobante emitir, CancellationToken ct) =>
            {
                var comprobante = await emitir.EjecutarAsync(solicitud, ct);
                return Results.Created($"/api/comprobantes/{comprobante.Id}", ComprobanteDetalle.Desde(comprobante));
            })
            .WithSummary("Emitir una factura o boleta")
            .WithDescription("Calcula el IGV, asigna el siguiente número de la serie, genera el XML UBL 2.1 y lo firma.");

        api.MapGet("/", async (FacturacionDbContext db, EstadoSunat? estado, int pagina = 1, int tamano = 20) =>
            {
                tamano = Math.Clamp(tamano, 1, 100);
                return await db.Comprobantes.AsNoTracking()
                    .Where(c => estado == null || c.Estado == estado)
                    .OrderByDescending(c => c.Id)
                    .Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano)
                    .Select(c => new ComprobanteResumen(
                        c.Id, c.Tipo, c.Serie + "-" + c.Correlativo, c.FechaEmision,
                        c.ClienteRazonSocial, c.Total, c.Estado))
                    .ToListAsync();
            })
            .WithSummary("Comprobantes emitidos, del más reciente al más antiguo")
            .WithDescription("Filtra por estado con ?estado=Pendiente, Aceptado, Rechazado o Error.");

        api.MapGet("/{id:int}", async (int id, FacturacionDbContext db) =>
                await db.Comprobantes.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id) is { } c
                    ? Results.Ok(ComprobanteDetalle.Desde(c))
                    : Results.NotFound())
            .WithSummary("Detalle de un comprobante");

        api.MapGet("/{id:int}/xml", async (int id, FacturacionDbContext db) =>
            {
                var c = await db.Comprobantes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (c?.XmlFirmado is null) return Results.NotFound();

                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(Encoding.UTF8.GetBytes(c.XmlFirmado), "application/xml", $"{c.NombreArchivo(ruc)}.xml");
            })
            .WithSummary("Descargar el XML firmado, con el nombre de archivo que exige SUNAT");

        api.MapGet("/{id:int}/pdf", async (int id, FacturacionDbContext db, IGeneradorPdf pdf, HttpContext ctx) =>
            {
                var c = await db.Comprobantes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (c is null) return Results.NotFound();

                var emisor = await db.Emisores.AsNoTracking().SingleAsync();
                // inline: el navegador lo muestra en lugar de descargarlo; "Guardar" usa este nombre.
                ctx.Response.Headers.ContentDisposition = $"inline; filename=\"{c.NombreArchivo(emisor.Ruc)}.pdf\"";
                return Results.File(pdf.Generar(c, emisor), "application/pdf");
            })
            .WithSummary("Representación impresa (PDF) con código QR")
            .WithDescription("Se genera al momento a partir del comprobante guardado; muestra el estado ante SUNAT.");

        api.MapPost("/{id:int}/enviar", async (int id, EnviarComprobante enviar, CancellationToken ct) =>
                ComprobanteDetalle.Desde(await enviar.EjecutarAsync(id, ct: ct)))
            .WithSummary("Enviar a SUNAT ahora")
            .WithDescription("Envía el comprobante pendiente sin esperar al envío automático y devuelve la respuesta de SUNAT. "
                + "Si SUNAT no responde, el comprobante sigue pendiente y se reintenta más tarde.");

        api.MapPost("/{id:int}/consultar-cdr", async (int id, ConsultarCdr consultar, CancellationToken ct) =>
            {
                var r = await consultar.EjecutarAsync(id, ct);
                return new RespuestaConsultaCdr(
                    r.Actualizado, r.Consulta.Codigo, r.Consulta.Mensaje, ComprobanteDetalle.Desde(r.Comprobante));
            })
            .WithSummary("Consultar en SUNAT el CDR de una factura en Error o Pendiente")
            .WithDescription("Usa el servicio getStatusCdr, que SUNAT ofrece solo en producción y solo para facturas. "
                + "Si SUNAT tiene el CDR, se guarda y el comprobante pasa a Aceptado o Rechazado; si no, queda como estaba "
                + "y la respuesta trae el código y mensaje de SUNAT.");

        api.MapGet("/{id:int}/cdr", async (int id, FacturacionDbContext db) =>
            {
                var c = await db.Comprobantes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (c?.Cdr is null) return Results.NotFound();

                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(c.Cdr, "application/zip", $"R-{c.NombreArchivo(ruc)}.zip");
            })
            .WithSummary("Descargar la constancia de recepción (CDR) de SUNAT");
    }
}
