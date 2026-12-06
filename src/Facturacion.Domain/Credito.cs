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
