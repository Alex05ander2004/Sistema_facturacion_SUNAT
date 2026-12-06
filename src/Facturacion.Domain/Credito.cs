namespace Facturacion.Domain;

/// <summary>Forma de pago de una factura (obligatoria desde la RS 193-2020/SUNAT).</summary>
public enum FormaPago
{
    /// <summary>Se paga todo al emitirla.</summary>
    Contado,
    /// <summary>Se paga todo o en parte después de emitirla, en una o más cuotas con fecha de vencimiento.</summary>
    Credito,
}

/// <summary>
/// Cuota de una factura al crédito: monto y vencimiento, que van en el XML, y si ya se cobró, que solo lleva
/// el sistema (SUNAT no se entera de los cobros).
/// </summary>
public sealed class ComprobanteCuota
{
    public int Id { get; private set; }
    /// <summary>1, 2, 3…: en el XML, Cuota001, Cuota002…</summary>
    public int Numero { get; private set; }
    public decimal Monto { get; private set; }
    public DateOnly Vencimiento { get; private set; }
    public DateOnly? FechaCobro { get; private set; }

    private ComprobanteCuota() { }

    internal ComprobanteCuota(int numero, decimal monto, DateOnly vencimiento)
    {
        Numero = numero;
        Monto = monto;
        Vencimiento = vencimiento;
    }

    public bool Cobrada => FechaCobro is not null;

    /// <summary>Identificador de la cuota en el XML: Cuota001.</summary>
    public string Identificador => $"Cuota{Numero:000}";

    internal void Cobrar(DateOnly fecha) => FechaCobro = fecha;

    internal void AnularCobro() => FechaCobro = null;
}

/// <summary>
/// Una cuota del cronograma de cobro de una factura al crédito.
/// </summary>
/// <param name="Documento">La factura o la nota de ajuste (motivo 13) que fijó la cuota; ahí se registra su cobro.</param>
/// <param name="PorCobrar">Lo que falta cobrar de la cuota: cero si ya se cobró o si una nota de crédito la cubrió.</param>
public sealed record CuotaDelCronograma(Comprobante Documento, ComprobanteCuota Cuota, decimal PorCobrar)
{
    public bool Cobrada => Cuota.Cobrada;
}

/// <summary>
/// Lo que falta cobrar de una factura al crédito, según sus notas de crédito vigentes.
/// <list type="bullet">
/// <item>Una nota de ajuste (motivo 13) reemplaza las cuotas sin cobrar por las suyas; la última vigente manda.</item>
/// <item>Las demás notas de crédito (devoluciones, descuentos, anulaciones) emitidas después del último ajuste
/// rebajan lo que falta cobrar, empezando por la última cuota.</item>
/// </list>
/// Una nota rechazada o dada de baja no cuenta, así que el cronograma vuelve a ser el anterior.
/// </summary>
public static class Cobranza
{
    /// <param name="notas">Notas del comprobante en el orden en que se emitieron.</param>
    public static IReadOnlyList<CuotaDelCronograma> Cronograma(Comprobante factura, IEnumerable<Comprobante> notas)
    {
        if (factura.FormaPago != FormaPago.Credito || factura.Tipo != TipoComprobante.Factura)
            return [];

        var vigentes = notas
            .Where(n => n.Tipo == TipoComprobante.NotaCredito && n.EstaVigente && n.ReferenciaId == factura.Id)
            .ToList();
        var ultimoAjuste = vigentes.FindLastIndex(n => n.MotivoNota == MotivoNotaCredito.AjusteCuotas);
        var vigente = ultimoAjuste < 0 ? factura : vigentes[ultimoAjuste];

        // Lo cobrado en cronogramas anteriores queda como historia.
        var anteriores = new[] { factura }
            .Concat(vigentes.Take(Math.Max(ultimoAjuste, 0)).Where(n => n.MotivoNota == MotivoNotaCredito.AjusteCuotas))
            .Where(d => d != vigente)
            .SelectMany(d => d.Cuotas.Where(q => q.Cobrada).OrderBy(q => q.Numero).Select(q => new CuotaDelCronograma(d, q, 0m)));

        var cuotas = vigente.Cuotas.OrderBy(q => q.Numero).ToList();
        var porCobrar = cuotas.Select(q => q.Cobrada || !factura.EstaVigente ? 0m : q.Monto).ToArray();
        var acreditado = vigentes.Skip(ultimoAjuste + 1)
            .Where(n => n.MotivoNota != MotivoNotaCredito.AjusteCuotas)
            .Sum(n => n.Total);
        for (var i = porCobrar.Length - 1; i >= 0 && acreditado > 0; i--)
        {
            var rebaja = Math.Min(acreditado, porCobrar[i]);
            porCobrar[i] -= rebaja;
            acreditado -= rebaja;
        }

        return anteriores.Concat(cuotas.Select((q, i) => new CuotaDelCronograma(vigente, q, porCobrar[i]))).ToList();
    }

    /// <summary>Lo que falta cobrar de la factura.</summary>
    public static decimal PorCobrar(Comprobante factura, IEnumerable<Comprobante> notas) =>
        Cronograma(factura, notas).Sum(q => q.PorCobrar);
}
