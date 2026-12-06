using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Api;

/// <param name="Hoy">Fecha de Perú con que se calculó el panel.</param>
/// <param name="Dia">Lo emitido hoy.</param>
/// <param name="Mes">Lo emitido desde el primer día del mes.</param>
/// <param name="UltimosDias">Los últimos <see cref="Panel.DiasDelGrafico"/> días, del más antiguo a hoy, incluidos los días sin ventas.</param>
/// <param name="PorCobrar">Cuotas de facturas al crédito que faltan cobrar.</param>
public sealed record PanelVentas(
    DateOnly Hoy, PeriodoVentas Dia, PeriodoVentas Mes, IReadOnlyList<VentaDia> UltimosDias, Atencion Atencion, PorCobrar PorCobrar);

/// <param name="Comprobantes">Facturas, boletas y notas emitidas en el periodo.</param>
/// <param name="PorMoneda">Ventas netas: las notas de crédito restan.</param>
/// <param name="EnSoles">Todo en soles: lo vendido en dólares, al tipo de cambio de cada comprobante.</param>
/// <param name="SinTipoCambio">Comprobantes en dólares que no tienen tipo de cambio y quedan fuera de <paramref name="EnSoles"/>.</param>
public sealed record PeriodoVentas(int Comprobantes, IReadOnlyList<VentasMoneda> PorMoneda, decimal EnSoles, int SinTipoCambio);

public sealed record VentasMoneda(string Moneda, decimal Total, decimal Igv);

public sealed record VentaDia(DateOnly Fecha, IReadOnlyList<TotalMoneda> Totales);

/// <param name="Pendientes">Por enviar uno por uno (las que van en resumen se cuentan aparte).</param>
/// <param name="BoletasPorInformar">Boletas y notas que esperan un resumen diario.</param>
/// <param name="PlazoMasProximo">Último día para informar la más antigua de ellas.</param>
public sealed record Atencion(int Rechazados, int ConError, int Pendientes, int BoletasPorInformar, DateOnly? PlazoMasProximo);

/// <param name="PorMoneda">Lo pendiente y, de eso, lo vencido, por moneda.</param>
/// <param name="Proximas">Las vencidas y las que vencen en los próximos <see cref="Panel.DiasPorVencer"/> días, la más antigua primero.</param>
public sealed record PorCobrar(IReadOnlyList<PorCobrarMoneda> PorMoneda, IReadOnlyList<CuotaPorCobrar> Proximas);

public sealed record PorCobrarMoneda(string Moneda, decimal Pendiente, int Cuotas, decimal Vencido, int CuotasVencidas);

public sealed record CuotaPorCobrar(
    int ComprobanteId, string Numero, string Cliente, int Cuota, int TotalCuotas, string Moneda, decimal Monto, DateOnly Vencimiento);

public static class Panel
{
    public const int DiasPorVencer = 30;
    public const int MaximoProximas = 8;

    public const int DiasDelGrafico = 30;

    public static void MapPanel(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/panel", async (FacturacionDbContext db, IReloj reloj, CancellationToken ct) =>
            {
                var hoy = reloj.Hoy;
                var inicioMes = new DateOnly(hoy.Year, hoy.Month, 1);
                var inicioGrafico = hoy.AddDays(-(DiasDelGrafico - 1));
                var desde = inicioMes < inicioGrafico ? inicioMes : inicioGrafico;

                // Lo rechazado no existe para SUNAT y lo dado de baja ya no cuenta como venta.
                var filas = await db.Comprobantes.AsNoTracking()
                    .Where(c => c.FechaEmision >= desde && c.FechaEmision <= hoy
                                && c.Estado != EstadoSunat.Rechazado && c.Estado != EstadoSunat.Anulado)
                    .GroupBy(c => new { c.FechaEmision, c.Moneda, Credito = c.Tipo == TipoComprobante.NotaCredito })
                    .Select(g => new Fila(g.Key.FechaEmision, g.Key.Moneda, g.Key.Credito, g.Count(),
                        g.Sum(c => c.Total), g.Sum(c => c.TotalIgv),
                        g.Sum(c => c.Moneda == Monedas.Soles ? c.Total : c.Total * (c.TipoCambio ?? 0m)),
                        g.Count(c => c.Moneda != Monedas.Soles && c.TipoCambio == null)))
                    .ToListAsync(ct);

                var atencion = await db.Comprobantes.AsNoTracking()
                    .Where(c => c.Estado == EstadoSunat.Rechazado || c.Estado == EstadoSunat.Error || c.Estado == EstadoSunat.Pendiente)
                    .GroupBy(c => new { c.Estado, PorInformar = c.PorResumen && !c.ResumenEnCurso })
                    .Select(g => new { g.Key.Estado, g.Key.PorInformar, Cantidad = g.Count(), MasAntigua = g.Min(c => c.FechaEmision) })
                    .ToListAsync(ct);
                // SUNAT no se entera de los cobros: lo pendiente sale de las cuotas sin fecha de cobro.
                // Las notas de crédito rebajan lo pendiente y un ajuste (motivo 13) cambia las cuotas: se calcula por factura.
                var facturas = await db.Comprobantes.AsNoTracking()
                    .Where(c => c.Tipo == TipoComprobante.Factura && c.FormaPago == FormaPago.Credito
                                && c.Estado != EstadoSunat.Rechazado && c.Estado != EstadoSunat.Anulado
                                && c.Cuotas.Any(q => q.FechaCobro == null))
                    .ToListAsync(ct);
                var ids = facturas.Select(f => f.Id).ToList();
                var notas = (await db.Comprobantes.AsNoTracking()
                        .Where(n => n.ReferenciaId != null && ids.Contains(n.ReferenciaId.Value))
                        .OrderBy(n => n.Id).ToListAsync(ct))
                    .ToLookup(n => n.ReferenciaId!.Value);
                var cuotas = facturas.SelectMany(f =>
                    {
                        var cronograma = Cobranza.Cronograma(f, notas[f.Id]);
                        var vigentes = cronograma.Count(q => q.Documento == cronograma[^1].Documento);
                        return cronograma.Where(q => q.PorCobrar > 0).Select(q => new CuotaPorCobrar(
                            f.Id, f.Numero, f.ClienteRazonSocial, q.Cuota.Numero, vigentes, f.Moneda, q.PorCobrar, q.Cuota.Vencimiento));
                    })
                    .ToList();

                var porInformar = atencion.Where(a => a.Estado == EstadoSunat.Pendiente && a.PorInformar).ToList();

                return new PanelVentas(
                    hoy,
                    Periodo(filas.Where(f => f.Fecha == hoy)),
                    Periodo(filas.Where(f => f.Fecha >= inicioMes)),
                    Enumerable.Range(0, DiasDelGrafico).Select(i => inicioGrafico.AddDays(i))
                        .Select(dia => new VentaDia(dia, filas.Where(f => f.Fecha == dia)
                            .GroupBy(f => f.Moneda).OrderBy(g => g.Key)
                            .Select(g => new TotalMoneda(g.Key, g.Sum(f => f.Signo * f.Total))).ToList()))
                        .ToList(),
                    new Atencion(
                        atencion.Where(a => a.Estado == EstadoSunat.Rechazado).Sum(a => a.Cantidad),
                        atencion.Where(a => a.Estado == EstadoSunat.Error).Sum(a => a.Cantidad),
                        atencion.Where(a => a.Estado == EstadoSunat.Pendiente && !a.PorInformar).Sum(a => a.Cantidad),
                        porInformar.Sum(a => a.Cantidad),
                        porInformar.Count > 0 ? ResumenDiario.FechaLimite(porInformar.Min(a => a.MasAntigua)) : null),
                    new PorCobrar(
                        cuotas.GroupBy(q => q.Moneda).OrderBy(g => g.Key)
                            .Select(g => new PorCobrarMoneda(g.Key, g.Sum(q => q.Monto), g.Count(),
                                g.Where(q => q.Vencimiento < hoy).Sum(q => q.Monto), g.Count(q => q.Vencimiento < hoy)))
                            .ToList(),
                        cuotas.Where(q => q.Vencimiento <= hoy.AddDays(DiasPorVencer))
                            .OrderBy(q => q.Vencimiento).ThenBy(q => q.ComprobanteId).ThenBy(q => q.Cuota)
                            .Take(MaximoProximas).ToList()));
            })
            .WithTags("Panel")
            .WithSummary("Ventas de hoy y del mes, ventas por día, lo que necesita atención y lo que falta cobrar")
            .WithDescription("Ventas netas por moneda, sin rechazados ni dados de baja: las notas de crédito restan. "
                + "El IGV es el del periodo, sin tipo de cambio: cada moneda por separado.");
    }

    private sealed record Fila(
        DateOnly Fecha, string Moneda, bool Credito, int Cantidad, decimal Total, decimal Igv, decimal EnSoles, int SinTipoCambio)
    {
        public int Signo => Credito ? -1 : 1;
    }

    private static PeriodoVentas Periodo(IEnumerable<Fila> filas)
    {
        var lista = filas.ToList();
        return new PeriodoVentas(
            lista.Sum(f => f.Cantidad),
            lista.GroupBy(f => f.Moneda).OrderBy(g => g.Key)
                .Select(g => new VentasMoneda(g.Key, g.Sum(f => f.Signo * f.Total), g.Sum(f => f.Signo * f.Igv)))
                .ToList(),
            Montos.Redondear(lista.Sum(f => f.Signo * f.EnSoles)),
            lista.Sum(f => f.SinTipoCambio));
    }
}
