using System.ComponentModel.DataAnnotations;
using System.Text;
using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Api;

public sealed record ClienteNuevo(TipoDocumentoIdentidad TipoDocumento, string NumeroDocumento, string RazonSocial, string? Direccion);

/// <param name="Moneda">PEN (soles, si se omite) o USD (dólares).</param>
/// <param name="Afectacion">Gravado (si se omite), Exonerado o Inafecto. Solo lo gravado lleva IGV.</param>
public sealed record ProductoNuevo(
    string Codigo, string Descripcion, string UnidadMedida, [property: Range(0.0001, 999999)] decimal ValorUnitario, string? Moneda = null,
    Afectacion Afectacion = Afectacion.Gravado);

public sealed record ComprobanteResumen(
    int Id, TipoComprobante Tipo, string Numero, DateOnly FechaEmision,
    string Cliente, decimal Total, EstadoSunat Estado, string? Referencia, string Moneda);

/// <param name="Acreditado">En una factura o boleta: cantidad ya devuelta con notas de crédito no rechazadas.</param>
/// <param name="ValorAcreditado">Valor de venta ya acreditado de la línea (sin IGV).</param>
/// <param name="IgvAcreditado">IGV ya acreditado de la línea.</param>
/// <param name="Gratuita">Se entregó gratis: valor de venta e IGV son referenciales y no se cobran.</param>
/// <param name="CodigoAfectacion">Catálogo 07: 10, 20 o 30; si es gratuita, 15, 21 o 31.</param>
public sealed record LineaDetalle(
    int Orden, string Codigo, string Descripcion, string UnidadMedida, decimal Cantidad,
    decimal ValorUnitario, decimal PrecioUnitario, decimal ValorVenta, decimal Igv,
    decimal Acreditado, decimal ValorAcreditado, decimal IgvAcreditado, Afectacion Afectacion,
    bool Gratuita, string CodigoAfectacion);

/// <summary>Datos propios de una nota de crédito o débito: qué comprobante modifica y por qué.</summary>
/// <param name="Motivo">Nombre del motivo (AnulacionOperacion, InteresesMora...).</param>
/// <param name="MotivoCodigo">Código SUNAT: catálogo 09 en crédito, 10 en débito.</param>
public sealed record DatosNota(
    int ReferenciaId, TipoComprobante ReferenciaTipo, string ReferenciaNumero, DateOnly ReferenciaFecha,
    string Motivo, string MotivoCodigo, string MotivoDescripcion, string Sustento);

/// <summary>Nota de crédito o débito emitida sobre el comprobante que se está viendo.</summary>
public sealed record NotaVinculada(
    int Id, TipoComprobante Tipo, string Numero, DateOnly FechaEmision, string Motivo, string MotivoDescripcion,
    decimal Total, EstadoSunat Estado);

/// <summary>Baja de un comprobante (comunicación de baja RA o resumen diario RC) y lo que respondió SUNAT.</summary>
public sealed record BajaDetalle(
    int Id, MedioBaja Medio, string Identificador, DateOnly Fecha, int ComprobanteId, string ComprobanteNumero, string Motivo,
    EstadoBaja Estado, string? Ticket, string? Codigo, string? Descripcion, IReadOnlyList<string> Observaciones,
    bool TieneCdr, int Intentos, DateTimeOffset? ProximoIntento, DateTimeOffset? FechaRespuesta)
{
    public static BajaDetalle Desde(ComunicacionBaja b) => new(
        b.Id, b.Medio, b.Identificador, b.Fecha, b.ComprobanteId, b.ComprobanteNumero, b.Motivo, b.Estado, b.Ticket,
        b.CodigoRespuesta, b.DescripcionRespuesta, b.Observaciones?.Split('\n') ?? [], b.Cdr is not null,
        b.Intentos, b.ProximoIntento, b.FechaRespuesta);
}

/// <summary>Resumen diario en que se informó (o intentó informar) el comprobante.</summary>
public sealed record ResumenVinculado(int Id, string Identificador, DateOnly Fecha, EstadoBaja Estado);

/// <param name="PorResumen">Se informa a SUNAT en el resumen diario de su fecha, no por su cuenta.</param>
/// <param name="ResumenEnCurso">Va en un resumen diario que SUNAT aún no resuelve.</param>
/// <param name="Resumenes">Resúmenes diarios que lo informaron o intentaron, el más reciente primero.</param>
/// <param name="FechaLimiteBaja">Último día para darlo de baja (comunicación de baja o resumen diario).</param>
/// <param name="BajaEnCurso">Hay una comunicación de baja que SUNAT aún no resuelve.</param>
/// <param name="Bajas">Comunicaciones de baja del comprobante, la más reciente primero.</param>
public sealed record ComprobanteDetalle(
    int Id, TipoComprobante Tipo, string Numero, DateOnly FechaEmision, string Moneda,
    TipoDocumentoIdentidad ClienteTipoDocumento, string ClienteNumeroDocumento, string ClienteRazonSocial,
    decimal TotalGravado, decimal TotalExonerado, decimal TotalInafecto, decimal TotalIgv, decimal Total, EstadoSunat Estado, string? HashFirma,
    RespuestaSunat Sunat, IReadOnlyList<LineaDetalle> Lineas, DatosNota? Nota, IReadOnlyList<NotaVinculada> Notas,
    DateOnly FechaLimiteBaja, bool BajaEnCurso, IReadOnlyList<BajaDetalle> Bajas,
    bool PorResumen, bool ResumenEnCurso, IReadOnlyList<ResumenVinculado> Resumenes, DetraccionDetalle? Detraccion,
    FormaPago FormaPago, decimal MontoPendiente, decimal PorCobrar, IReadOnlyList<CuotaDetalle> Cuotas, decimal? TipoCambio,
    decimal TotalGratuito, decimal IgvGratuito)
{
    /// <summary>Detalle con las notas y las comunicaciones de baja del comprobante, leídas de la base.</summary>
    public static async Task<ComprobanteDetalle> CargarAsync(Comprobante c, FacturacionDbContext db, CancellationToken ct = default)
    {
        var notas = c.Tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito
            ? []
            : await db.Comprobantes.AsNoTracking().Where(n => n.ReferenciaId == c.Id).OrderBy(n => n.Id).ToListAsync(ct);
        var bajas = await db.Bajas.AsNoTracking().Where(b => b.ComprobanteId == c.Id).OrderByDescending(b => b.Id).ToListAsync(ct);
        var resumenes = c.PorResumen
            ? (await db.Resumenes.AsNoTracking().Where(r => r.Lineas.Any(l => l.ComprobanteId == c.Id))
                    .OrderByDescending(r => r.Id).ToListAsync(ct))
                .Select(r => new ResumenVinculado(r.Id, r.Identificador, r.Fecha, r.Estado)).ToList()
            : [];
        return Desde(c, notas, bajas, resumenes);
    }

    public static ComprobanteDetalle Desde(
        Comprobante c, IReadOnlyCollection<Comprobante> notas, IReadOnlyCollection<ComunicacionBaja>? bajas = null,
        IReadOnlyList<ResumenVinculado>? resumenes = null)
    {
        return Desde(c, notas, Acreditado.PorLinea(notas), bajas ?? [], resumenes ?? []);
    }

    private static ComprobanteDetalle Desde(
        Comprobante c, IReadOnlyCollection<Comprobante> notas, Dictionary<int, Acreditado> acreditado,
        IReadOnlyCollection<ComunicacionBaja> bajas, IReadOnlyList<ResumenVinculado> resumenes) => new(
        c.Id, c.Tipo, c.Numero, c.FechaEmision, c.Moneda,
        c.ClienteTipoDocumento, c.ClienteNumeroDocumento, c.ClienteRazonSocial,
        c.TotalGravado, c.TotalExonerado, c.TotalInafecto, c.TotalIgv, c.Total, c.Estado, c.HashFirma,
        new RespuestaSunat(c.CodigoRespuestaSunat, c.DescripcionRespuestaSunat,
            c.ObservacionesSunat?.Split('\n') ?? [], c.Cdr is not null,
            c.IntentosEnvio, c.ProximoIntento, c.FechaRespuestaSunat),
        c.Lineas.Select(l => new LineaDetalle(
            l.Orden, l.CodigoProducto, l.Descripcion, l.UnidadMedida, l.Cantidad,
            l.ValorUnitario, l.PrecioUnitario, l.ValorVenta, l.Igv,
            acreditado.GetValueOrDefault(l.Orden).Cantidad,
            acreditado.GetValueOrDefault(l.Orden).ValorVenta,
            acreditado.GetValueOrDefault(l.Orden).Igv,
            l.Afectacion, l.Gratuita, l.CodigoAfectacion)).ToList(),
        c is { ReferenciaId: { } refId, ReferenciaTipo: { } refTipo, ReferenciaNumero: { } refNumero, ReferenciaFecha: { } refFecha }
            && Motivo(c) is { } m
            ? new DatosNota(refId, refTipo, refNumero, refFecha, m.Nombre, m.Codigo, m.Descripcion, c.SustentoNota ?? "")
            : null,
        notas.Select(n => new NotaVinculada(
            n.Id, n.Tipo, n.Numero, n.FechaEmision, Motivo(n)?.Nombre ?? "", Motivo(n)?.Descripcion ?? "", n.Total, n.Estado)).ToList(),
        ComunicacionBaja.FechaLimite(c), c.BajaEnCurso, bajas.Select(BajaDetalle.Desde).ToList(),
        c.PorResumen, c.ResumenEnCurso, resumenes,
        c is { DetraccionCodigo: { } codigo, DetraccionPorcentaje: { } porcentaje, DetraccionMonto: { } monto, DetraccionCuenta: { } cuenta }
            ? new DetraccionDetalle(codigo, Detracciones.Buscar(codigo)?.Descripcion ?? "", porcentaje, monto, cuenta)
            : null,
        c.FormaPago, c.MontoPendiente, CuotasDe(c, notas).Sum(q => q.PorCobrar), CuotasDe(c, notas), c.TipoCambio,
        c.TotalGratuito, c.IgvGratuito);

    /// <summary>
    /// En una factura, su cronograma vigente (con lo cobrado en cronogramas anteriores); en una nota de ajuste,
    /// las cuotas que informa.
    /// </summary>
    private static List<CuotaDetalle> CuotasDe(Comprobante c, IReadOnlyCollection<Comprobante> notas) =>
        c.Tipo == TipoComprobante.Factura
            ? Cobranza.Cronograma(c, notas).Select(q => new CuotaDetalle(
                q.Documento.Id, q.Documento.Numero, q.Cuota.Numero, q.Cuota.Monto, q.Cuota.Vencimiento, q.Cuota.FechaCobro,
                q.PorCobrar)).ToList()
            : c.Cuotas.OrderBy(q => q.Numero).Select(q => new CuotaDetalle(
                c.Id, c.Numero, q.Numero, q.Monto, q.Vencimiento, q.FechaCobro, q.Cobrada ? 0m : q.Monto)).ToList();

    private static (string Nombre, string Codigo, string Descripcion)? Motivo(Comprobante c) => c switch
    {
        { MotivoNota: { } m } => (m.ToString(), m.Codigo(), m.Descripcion()),
        { MotivoDebito: { } m } => (m.ToString(), m.Codigo(), m.Descripcion()),
        _ => null,
    };
}

public sealed record CambioEnvioBoletas(ModoEnvioBoletas Modo);

/// <summary>Resumen diario que informa boletas y notas (estado 1), con sus comprobantes.</summary>
public sealed record ResumenDetalle(
    int Id, string Identificador, DateOnly Fecha, DateOnly FechaEmision, EstadoBaja Estado, string? Ticket,
    string? Codigo, string? Descripcion, IReadOnlyList<string> Observaciones, bool TieneCdr, int Intentos,
    DateTimeOffset? ProximoIntento, DateTimeOffset? FechaRespuesta, IReadOnlyList<ResumenLineaDetalle> Lineas)
{
    public static ResumenDetalle Desde(ResumenDiario r) => new(
        r.Id, r.Identificador, r.Fecha, r.FechaEmision, r.Estado, r.Ticket, r.CodigoRespuesta, r.DescripcionRespuesta,
        r.Observaciones?.Split('\n') ?? [], r.Cdr is not null, r.Intentos, r.ProximoIntento, r.FechaRespuesta,
        r.Lineas.OrderBy(l => l.Orden).Select(l => new ResumenLineaDetalle(
            l.Orden, l.ComprobanteId, l.ComprobanteTipo, l.ComprobanteNumero, l.Moneda, l.Total)).ToList());
}

public sealed record ResumenLineaDetalle(int Orden, int ComprobanteId, TipoComprobante Tipo, string Numero, string Moneda, decimal Total);

/// <summary>Resumen diario en la lista: sin el detalle de sus líneas.</summary>
public sealed record ResumenFila(
    int Id, string Identificador, DateOnly Fecha, DateOnly FechaEmision, EstadoBaja Estado, int Comprobantes,
    string? Codigo, string? Descripcion);

/// <summary>Boletas y notas de una fecha de emisión que aún no se informan a SUNAT.</summary>
/// <param name="Pendientes">Esperan su primer resumen.</param>
/// <param name="EnError">Su resumen no se completó; se pueden volver a informar.</param>
/// <param name="FechaLimite">Último día para informarlas.</param>
public sealed record FechaPorInformar(DateOnly FechaEmision, int Pendientes, int EnError, DateOnly FechaLimite, IReadOnlyList<TotalMoneda> Totales);

public sealed record TotalMoneda(string Moneda, decimal Total);

/// <param name="Monto">En soles: lo que el cliente deposita en la cuenta del Banco de la Nación.</param>
public sealed record DetraccionDetalle(string Codigo, string Descripcion, decimal Porcentaje, decimal Monto, string Cuenta);

public sealed record CambioCuentaDetracciones(string? Cuenta);

/// <param name="Fecha">La del tipo de cambio: si es anterior a la consultada, es el último publicado.</param>
/// <param name="Vigente">La fecha que se consultó.</param>
public sealed record TipoCambioDetalle(DateOnly Fecha, decimal Compra, decimal Venta, OrigenTipoCambio Origen, DateOnly Vigente)
{
    public static TipoCambioDetalle Desde(TipoCambio t, DateOnly vigente) => new(t.Fecha, t.Compra, t.Venta, t.Origen, vigente);
}

/// <param name="Fecha">Si no se indica, hoy.</param>
public sealed record RegistroTipoCambio(DateOnly? Fecha, decimal Compra, decimal Venta);

/// <param name="ComprobanteId">La factura o la nota de ajuste (motivo 13) que fijó la cuota: su cobro se registra ahí.</param>
/// <param name="Documento">Número de ese comprobante.</param>
/// <param name="Numero">1, 2, 3…: en el XML, Cuota001, Cuota002…</param>
/// <param name="FechaCobro">Cuándo se cobró; null si sigue por cobrar. SUNAT no se entera de los cobros.</param>
/// <param name="PorCobrar">Lo que falta cobrar: cero si se cobró o si una nota de crédito la cubrió.</param>
public sealed record CuotaDetalle(
    int ComprobanteId, string Documento, int Numero, decimal Monto, DateOnly Vencimiento, DateOnly? FechaCobro, decimal PorCobrar);

/// <param name="Fecha">Día en que se cobró; si no se indica, hoy.</param>
public sealed record CobroCuota(DateOnly? Fecha);

public sealed record NuevoResumen(DateOnly FechaEmision);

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
                    .Select(p => new { p.Id, p.Codigo, p.Descripcion, p.UnidadMedida, p.ValorUnitario, p.PrecioUnitario, p.Moneda, p.Afectacion })
                    .ToListAsync())
            .WithSummary("Lista de productos, con precio con y sin IGV, su moneda y su afectación al IGV");

        api.MapPost("/productos", async (ProductoNuevo nuevo, FacturacionDbContext db) =>
            {
                var producto = Producto.Crear(nuevo.Codigo, nuevo.Descripcion, nuevo.UnidadMedida, nuevo.ValorUnitario, nuevo.Moneda, nuevo.Afectacion);
                if (await db.Productos.AnyAsync(p => p.Codigo == producto.Codigo))
                    throw new DomainException($"Ya existe un producto con el código {producto.Codigo}.");

                db.Productos.Add(producto);
                await db.SaveChangesAsync();
                return Results.Created($"/api/productos/{producto.Id}", producto);
            })
            .WithSummary("Registrar un producto (valor unitario sin IGV)")
            .WithDescription("La moneda (PEN o USD) fija en qué comprobantes va: uno en dólares solo lleva productos en dólares.");
    }

    public static void MapComprobantes(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/comprobantes").WithTags("Comprobantes");

        api.MapPost("/", async (EmitirComprobanteSolicitud solicitud, EmitirComprobante emitir, CancellationToken ct) =>
            {
                var comprobante = await emitir.EjecutarAsync(solicitud, ct);
                return Results.Created($"/api/comprobantes/{comprobante.Id}", ComprobanteDetalle.Desde(comprobante, []));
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
                        c.ClienteRazonSocial, c.Total, c.Estado, c.ReferenciaNumero, c.Moneda))
                    .ToListAsync();
            })
            .WithSummary("Comprobantes emitidos, del más reciente al más antiguo")
            .WithDescription("Filtra por estado con ?estado=Pendiente, Aceptado, Rechazado, Error o Anulado.");

        api.MapGet("/{id:int}", async (int id, FacturacionDbContext db, CancellationToken ct) =>
                await db.Comprobantes.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } c
                    ? Results.Ok(await ComprobanteDetalle.CargarAsync(c, db, ct))
                    : Results.NotFound())
            .WithSummary("Detalle de un comprobante")
            .WithDescription("En una factura o boleta incluye sus notas de crédito y, por línea, lo ya devuelto. "
                + "En una nota de crédito incluye el comprobante que modifica y el motivo.");

        api.MapPost("/{id:int}/notas-credito",
                async (int id, EmitirNotaCreditoSolicitud solicitud, EmitirNotaCredito emitir, FacturacionDbContext db, CancellationToken ct) =>
            {
                var nota = await emitir.EjecutarAsync(id, solicitud, ct);
                return Results.Created($"/api/comprobantes/{nota.Id}", ComprobanteDetalle.Desde(nota, []));
            })
            .WithSummary("Emitir una nota de crédito sobre una factura o boleta aceptada")
            .WithDescription("Motivos: AnulacionOperacion, AnulacionErrorRuc (solo facturas) y DevolucionTotal acreditan todo el "
                + "comprobante y solo caben si no tiene otras notas. DevolucionPorItem acredita los ítems indicados "
                + "(orden de la línea y cantidad), hasta lo que falte devolver. DescuentoGlobal rebaja un importe con IGV del "
                + "comprobante entero (importe); DescuentoPorItem, de las líneas indicadas (descuentos: orden e importe con IGV). "
                + "Ninguna nota acredita más de lo que queda del comprobante tras las anteriores. Sin serie, se usa FC01 para facturas y BC01 para boletas. "
                + "La nota queda pendiente de envío a SUNAT, como cualquier comprobante.");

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

        api.MapPost("/{id:int}/notas-debito",
                async (int id, EmitirNotaDebitoSolicitud solicitud, EmitirNotaDebito emitir, CancellationToken ct) =>
            {
                var nota = await emitir.EjecutarAsync(id, solicitud, ct);
                return Results.Created($"/api/comprobantes/{nota.Id}", ComprobanteDetalle.Desde(nota, []));
            })
            .WithSummary("Emitir una nota de débito sobre una factura o boleta aceptada")
            .WithDescription("Motivos (catálogo 10): InteresesMora, AumentoValor y OtrosConceptos. Cada concepto lleva descripción, "
                + "cantidad, valor unitario sin IGV y afectación: Gravado (suma IGV 18 %) o Inafecto (sin IGV). "
                + "Sin serie, se usa FD01 para facturas y BD01 para boletas. La nota queda pendiente de envío a SUNAT.");

        api.MapPost("/{id:int}/enviar", async (int id, EnviarComprobante enviar, FacturacionDbContext db, CancellationToken ct) =>
                await ComprobanteDetalle.CargarAsync(await enviar.EjecutarAsync(id, ct: ct), db, ct))
            .WithSummary("Enviar a SUNAT ahora")
            .WithDescription("Envía el comprobante pendiente sin esperar al envío automático y devuelve la respuesta de SUNAT. "
                + "Si SUNAT no responde, el comprobante sigue pendiente y se reintenta más tarde. Una boleta que va por "
                + "resumen diario no se envía sola: se informa con POST /api/resumenes.");

        api.MapPost("/{id:int}/consultar-cdr", async (int id, ConsultarCdr consultar, FacturacionDbContext db, CancellationToken ct) =>
            {
                var r = await consultar.EjecutarAsync(id, ct);
                return new RespuestaConsultaCdr(
                    r.Actualizado, r.Consulta.Codigo, r.Consulta.Mensaje, await ComprobanteDetalle.CargarAsync(r.Comprobante, db, ct));
            })
            .WithSummary("Consultar en SUNAT el CDR de una factura (o nota de una factura) en Error o Pendiente")
            .WithDescription("Usa el servicio getStatusCdr, que SUNAT ofrece solo en producción y solo para facturas y sus notas. "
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

        api.MapPost("/{id:int}/cuotas/{numero:int}/cobro",
                async (int id, int numero, CobroCuota? cobro, RegistrarCobro registrar, FacturacionDbContext db, CancellationToken ct) =>
                    await registrar.CobrarAsync(id, numero, cobro?.Fecha, ct) is { } factura
                        ? Results.Ok(await ComprobanteDetalle.CargarAsync(factura, db, ct))
                        : Results.NotFound())
            .WithSummary("Registrar el cobro de una cuota")
            .WithDescription("La cuota es de la factura al crédito o de la nota de ajuste (motivo 13) que fijó el cronograma "
                + "vigente, y debe tener saldo. Devuelve la factura. El cobro queda en el sistema; SUNAT no lo recibe.");

        api.MapDelete("/{id:int}/cuotas/{numero:int}/cobro",
                async (int id, int numero, RegistrarCobro registrar, FacturacionDbContext db, CancellationToken ct) =>
                    await registrar.AnularAsync(id, numero, ct) is { } factura
                        ? Results.Ok(await ComprobanteDetalle.CargarAsync(factura, db, ct))
                        : Results.NotFound())
            .WithSummary("Deshacer el cobro de una cuota")
            .WithDescription("Para un cobro registrado por error: la cuota vuelve a quedar por cobrar. Un cobro anterior a un "
                + "ajuste de cuotas no se deshace, porque el ajuste ya lo descontó.");

        api.MapPost("/{id:int}/baja", async (int id, DarDeBajaSolicitud solicitud, DarDeBaja dar, CancellationToken ct) =>
            {
                var baja = await dar.EjecutarAsync(id, solicitud, ct);
                return Results.Created($"/api/bajas/{baja.Id}", BajaDetalle.Desde(baja));
            })
            .WithSummary("Dar de baja ante SUNAT un comprobante aceptado")
            .WithDescription($"Hasta {ComunicacionBaja.PlazoDias} días calendario desde la emisión y sin notas vigentes. Una factura "
                + "o su nota va en una comunicación de baja RA-AAAAMMDD-N; una boleta o su nota, en un resumen diario RC-AAAAMMDD-N "
                + "con estado 3 (anulado). Se firma y se envía (sendSummary). Si SUNAT resuelve el ticket enseguida, la respuesta "
                + "ya trae el resultado; si no, queda EnProceso y el envío automático lo consulta.");
    }

    public static void MapResumenes(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/emisor/envio-boletas", async (CambioEnvioBoletas cambio, FacturacionDbContext db) =>
            {
                if (!Enum.IsDefined(cambio.Modo))
                    throw new DomainException("El modo de envío debe ser Individual o ResumenDiario.");
                var emisor = await db.Emisores.SingleAsync();
                emisor.EnvioBoletas = cambio.Modo;
                await db.SaveChangesAsync();
                return emisor;
            })
            .RequireAuthorization(ConfiguracionSesion.PoliticaAdministrador)
            .WithTags("Catálogos")
            .WithSummary("Elegir cómo se informan a SUNAT las boletas y sus notas (solo administradores)")
            .WithDescription("Individual: cada una con sendBill, como las facturas. ResumenDiario: se agrupan por fecha de emisión "
                + "en un resumen diario RC con estado 1. Aplica a lo que se emita desde ahora; lo ya emitido sigue como estaba.");

        app.MapPut("/api/emisor/cuenta-detracciones", async (CambioCuentaDetracciones cambio, FacturacionDbContext db) =>
            {
                var emisor = await db.Emisores.SingleAsync();
                emisor.CambiarCuentaDetracciones(cambio.Cuenta);
                await db.SaveChangesAsync();
                return emisor;
            })
            .RequireAuthorization(ConfiguracionSesion.PoliticaAdministrador)
            .WithTags("Catálogos")
            .WithSummary("Registrar la cuenta de detracciones de la empresa en el Banco de la Nación (solo administradores)")
            .WithDescription("Va en cada factura sujeta a detracción. Vacía, la quita: desde entonces no se pueden emitir facturas con detracción.");

        app.MapGet("/api/tipo-cambio", async (TiposDeCambio tipos, IReloj reloj, DateOnly? fecha, CancellationToken ct) =>
                await tipos.ParaAsync(fecha ?? reloj.Hoy, ct) is { } tipo
                    ? Results.Ok(TipoCambioDetalle.Desde(tipo, fecha ?? reloj.Hoy))
                    : Results.NotFound())
            .WithTags("Catálogos")
            .WithSummary("Tipo de cambio del dólar que rige un día (hoy, si no se indica ?fecha=AAAA-MM-DD)")
            .WithDescription("El registrado para esa fecha o, si no hay, el último publicado en los "
                + $"{TipoCambio.DiasDeVigencia} días anteriores. El de hoy se consulta a SUNAT la primera vez y queda guardado. "
                + "404 si no hay ninguno: un administrador lo registra con PUT /api/tipo-cambio.");

        app.MapPut("/api/tipo-cambio", async (RegistroTipoCambio registro, TiposDeCambio tipos, IReloj reloj, CancellationToken ct) =>
                TipoCambioDetalle.Desde(
                    await tipos.RegistrarAsync(registro.Fecha ?? reloj.Hoy, registro.Compra, registro.Venta, ct), registro.Fecha ?? reloj.Hoy))
            .RequireAuthorization(ConfiguracionSesion.PoliticaAdministrador)
            .WithTags("Catálogos")
            .WithSummary("Registrar a mano el tipo de cambio de un día (solo administradores)")
            .WithDescription("Para cuando SUNAT no responde, o para corregirlo. Lo ya emitido conserva el tipo de cambio con que se emitió.");

        app.MapGet("/api/detracciones", () => Detracciones.Servicios)
            .WithTags("Catálogos")
            .WithSummary("Servicios sujetos a detracción que el sistema maneja, con su porcentaje")
            .WithDescription($"Anexo 3 del SPOT (catálogo 54). Solo facturas en soles de más de S/ {Detracciones.MontoMinimo:0.00}.");

        var api = app.MapGroup("/api/resumenes").WithTags("Resumen diario");

        api.MapGet("/", async (FacturacionDbContext db, int pagina = 1, int tamano = 20) =>
            {
                tamano = Math.Clamp(tamano, 1, 100);
                var resumenes = await db.Resumenes.AsNoTracking().OrderByDescending(r => r.Id)
                    .Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano)
                    .Select(r => new { r.Id, r.Fecha, r.Correlativo, r.FechaEmision, r.Estado, Comprobantes = r.Lineas.Count(), r.CodigoRespuesta, r.DescripcionRespuesta })
                    .ToListAsync();
                return resumenes.Select(r => new ResumenFila(
                    r.Id, $"RC-{r.Fecha:yyyyMMdd}-{r.Correlativo}", r.Fecha, r.FechaEmision, r.Estado, r.Comprobantes,
                    r.CodigoRespuesta, r.DescripcionRespuesta)).ToList();
            })
            .WithSummary("Resúmenes diarios que informan boletas, del más reciente al más antiguo");

        api.MapGet("/por-informar", async (FacturacionDbContext db) =>
            {
                var filas = await db.Comprobantes.AsNoTracking()
                    .Where(c => c.PorResumen && !c.ResumenEnCurso && (c.Estado == EstadoSunat.Pendiente || c.Estado == EstadoSunat.Error))
                    .GroupBy(c => new { c.FechaEmision, c.Estado, c.Moneda })
                    .Select(g => new { g.Key.FechaEmision, g.Key.Estado, g.Key.Moneda, Cantidad = g.Count(), Total = g.Sum(c => c.Total) })
                    .ToListAsync();
                return filas.GroupBy(f => f.FechaEmision).OrderBy(g => g.Key)
                    .Select(g => new FechaPorInformar(
                        g.Key,
                        g.Where(f => f.Estado == EstadoSunat.Pendiente).Sum(f => f.Cantidad),
                        g.Where(f => f.Estado == EstadoSunat.Error).Sum(f => f.Cantidad),
                        ResumenDiario.FechaLimite(g.Key),
                        g.GroupBy(f => f.Moneda).OrderBy(m => m.Key)
                            .Select(m => new TotalMoneda(m.Key, m.Sum(f => f.Total))).ToList()))
                    .ToList();
            })
            .WithSummary("Boletas y notas por informar en un resumen diario, agrupadas por fecha de emisión");

        api.MapPost("/", async (NuevoResumen nuevo, EnviarResumenDiario enviar, CancellationToken ct) =>
            {
                var resumen = await enviar.EjecutarAsync(nuevo.FechaEmision, incluirErrores: true, ct);
                return Results.Created($"/api/resumenes/{resumen.Id}", ResumenDetalle.Desde(resumen));
            })
            .WithSummary("Informar ahora las boletas de una fecha en un resumen diario")
            .WithDescription($"Agrupa hasta {ResumenDiario.MaximoLineas} boletas y notas por resumen de esa fecha de emisión (las pendientes "
                + "y las que quedaron en Error tras un resumen fallido), arma el RC con estado 1, lo firma y lo envía. Si SUNAT "
                + "resuelve el ticket enseguida, la respuesta ya trae el resultado; si no, queda EnProceso y el envío automático "
                + "lo consulta. El envío automático informa solo, desde el día siguiente, las pendientes de días anteriores.");

        api.MapGet("/{id:int}", async (int id, FacturacionDbContext db) =>
                await db.Resumenes.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id) is { } r
                    ? Results.Ok(ResumenDetalle.Desde(r))
                    : Results.NotFound())
            .WithSummary("Detalle de un resumen diario, con sus comprobantes");

        api.MapPost("/{id:int}/procesar", async (int id, ProcesarResumen procesar, CancellationToken ct) =>
                ResumenDetalle.Desde(await procesar.EjecutarAsync(id, ct: ct)))
            .WithSummary("Enviar ahora el resumen pendiente, o consultar su ticket en SUNAT");

        api.MapGet("/{id:int}/xml", async (int id, FacturacionDbContext db) =>
            {
                var r = await db.Resumenes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (r?.XmlFirmado is null) return Results.NotFound();
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(Encoding.UTF8.GetBytes(r.XmlFirmado), "application/xml", $"{r.NombreArchivo(ruc)}.xml");
            })
            .WithSummary("Descargar el XML firmado del resumen diario");

        api.MapGet("/{id:int}/cdr", async (int id, FacturacionDbContext db) =>
            {
                var r = await db.Resumenes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (r?.Cdr is null) return Results.NotFound();
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(r.Cdr, "application/zip", $"R-{r.NombreArchivo(ruc)}.zip");
            })
            .WithSummary("Descargar la constancia de SUNAT del resumen diario");
    }

    public static void MapBajas(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/bajas").WithTags("Comunicaciones de baja");

        api.MapGet("/{id:int}", async (int id, FacturacionDbContext db) =>
                await db.Bajas.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id) is { } b
                    ? Results.Ok(BajaDetalle.Desde(b))
                    : Results.NotFound())
            .WithSummary("Detalle de una comunicación de baja");

        api.MapPost("/{id:int}/procesar", async (int id, ProcesarBaja procesar, CancellationToken ct) =>
                BajaDetalle.Desde(await procesar.EjecutarAsync(id, ct: ct)))
            .WithSummary("Enviar ahora la comunicación pendiente, o consultar su ticket en SUNAT")
            .WithDescription("Avanza un paso sin esperar al envío automático: sendSummary si está Pendiente, getStatus si está EnProceso.");

        api.MapGet("/{id:int}/xml", async (int id, FacturacionDbContext db) =>
            {
                var b = await db.Bajas.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (b?.XmlFirmado is null) return Results.NotFound();
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(Encoding.UTF8.GetBytes(b.XmlFirmado), "application/xml", $"{b.NombreArchivo(ruc)}.xml");
            })
            .WithSummary("Descargar el XML firmado de la comunicación de baja");

        api.MapGet("/{id:int}/cdr", async (int id, FacturacionDbContext db) =>
            {
                var b = await db.Bajas.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
                if (b?.Cdr is null) return Results.NotFound();
                var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync();
                return Results.File(b.Cdr, "application/zip", $"R-{b.NombreArchivo(ruc)}.zip");
            })
            .WithSummary("Descargar la constancia de SUNAT de la comunicación de baja");
    }
}
