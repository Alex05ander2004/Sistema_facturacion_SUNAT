namespace Facturacion.Domain;

/// <summary>Catálogo 01 de SUNAT: tipo de comprobante.</summary>
public enum TipoComprobante
{
    Factura = 1,
    Boleta = 3,
    NotaCredito = 7,
    NotaDebito = 8,
}

/// <summary>
/// Catálogo 10 de SUNAT: motivo de la nota de débito. Quedan fuera los ajustes de exportación
/// y los del IVAP, que el sistema no maneja.
/// </summary>
public enum MotivoNotaDebito
{
    InteresesMora = 1,
    AumentoValor = 2,
    OtrosConceptos = 3,
}

/// <summary>Catálogo 07 de SUNAT: afectación al IGV de cada línea (solo las que maneja el sistema).</summary>
public enum Afectacion
{
    /// <summary>Gravado, operación onerosa: lleva IGV.</summary>
    Gravado = 10,
    /// <summary>Exonerado, operación onerosa: la ley lo libera del IGV (apéndice I de la Ley del IGV, Amazonía...).</summary>
    Exonerado = 20,
    /// <summary>Inafecto, operación onerosa: no lleva IGV.</summary>
    Inafecto = 30,
}

/// <summary>
/// Catálogo 09 de SUNAT: motivo de la nota de crédito. Los que anulan o devuelven ítems del
/// comprobante original y los descuentos posteriores a la venta (global o por ítem).
/// </summary>
public enum MotivoNotaCredito
{
    AnulacionOperacion = 1,
    AnulacionErrorRuc = 2,
    DescuentoGlobal = 4,
    DescuentoPorItem = 5,
    DevolucionTotal = 6,
    DevolucionPorItem = 7,
    /// <summary>Corrige el monto neto pendiente de pago y/o las fechas y montos de las cuotas de una factura al crédito.</summary>
    AjusteCuotas = 13,
}

/// <summary>Catálogo 06 de SUNAT: tipo de documento de identidad.</summary>
public enum TipoDocumentoIdentidad
{
    SinDocumento = 0,
    Dni = 1,
    Ruc = 6,
}

/// <summary>Estado del comprobante frente a SUNAT.</summary>
public enum EstadoSunat
{
    /// <summary>Generado y firmado, aún no enviado o esperando un reintento.</summary>
    Pendiente,
    /// <summary>SUNAT lo aceptó; puede tener observaciones.</summary>
    Aceptado,
    /// <summary>SUNAT lo rechazó. El número queda usado y no se puede volver a enviar.</summary>
    Rechazado,
    /// <summary>SUNAT no lo recibió y reintentar no sirve: hay que revisarlo a mano.</summary>
    Error,
    /// <summary>Estuvo aceptado y SUNAT aceptó su baja (comunicación de baja o resumen diario): ya no tiene valor tributario.</summary>
    Anulado,
}

public static class Catalogos
{
    /// <summary>Código de dos dígitos que usa SUNAT ("01", "03").</summary>
    public static string Codigo(this TipoComprobante tipo) => ((int)tipo).ToString("00");

    public static string Codigo(this TipoDocumentoIdentidad tipo) => ((int)tipo).ToString();

    public static string Codigo(this MotivoNotaCredito motivo) => ((int)motivo).ToString("00");

    public static string Descripcion(this MotivoNotaCredito motivo) => motivo switch
    {
        MotivoNotaCredito.AnulacionOperacion => "Anulación de la operación",
        MotivoNotaCredito.AnulacionErrorRuc => "Anulación por error en el RUC",
        MotivoNotaCredito.DescuentoGlobal => "Descuento global",
        MotivoNotaCredito.DescuentoPorItem => "Descuento por ítem",
        MotivoNotaCredito.DevolucionTotal => "Devolución total",
        MotivoNotaCredito.DevolucionPorItem => "Devolución por ítem",
        MotivoNotaCredito.AjusteCuotas => "Ajuste de montos y fechas de pago",
        _ => motivo.ToString(),
    };

    public static string Codigo(this MotivoNotaDebito motivo) => ((int)motivo).ToString("00");

    public static string Descripcion(this MotivoNotaDebito motivo) => motivo switch
    {
        MotivoNotaDebito.InteresesMora => "Intereses por mora",
        MotivoNotaDebito.AumentoValor => "Aumento en el valor",
        MotivoNotaDebito.OtrosConceptos => "Penalidades / otros conceptos",
        _ => motivo.ToString(),
    };

    public static string Codigo(this Afectacion afectacion) => ((int)afectacion).ToString();

    public static string Descripcion(this Afectacion afectacion) => afectacion switch
    {
        Afectacion.Exonerado => "Exonerado",
        Afectacion.Inafecto => "Inafecto",
        _ => "Gravado",
    };

    /// <summary>Precio con IGV a partir del valor sin IGV: solo lo gravado lleva IGV.</summary>
    public static decimal PrecioDesde(this Afectacion afectacion, decimal valorUnitario) =>
        Montos.Redondear(afectacion == Afectacion.Gravado ? valorUnitario * (1 + Montos.TasaIgv) : valorUnitario);

    /// <summary>IGV de un valor de venta según la afectación.</summary>
    public static decimal IgvDe(this Afectacion afectacion, decimal valorVenta) =>
        afectacion == Afectacion.Gravado ? Montos.Redondear(valorVenta * Montos.TasaIgv) : 0m;

    /// <summary>
    /// Catálogo 07 de una línea entregada gratis, como bonificación: 15 (gravado, retiro por bonificaciones),
    /// 21 (exonerado, transferencia gratuita) o 31 (inafecto, retiro por bonificación).
    /// </summary>
    public static string CodigoGratuito(this Afectacion afectacion) => afectacion switch
    {
        Afectacion.Exonerado => "21",
        Afectacion.Inafecto => "31",
        _ => "15",
    };

    /// <summary>Catálogo 05: tributo de las operaciones gratuitas.</summary>
    public static readonly (string Id, string Nombre, string TipoInternacional) TributoGratuito = ("9996", "GRA", "FRE");

    /// <summary>Catálogo 52: leyenda de un comprobante que solo entrega bienes o servicios gratis.</summary>
    public const string CodigoLeyendaGratuita = "1002";
    public const string LeyendaGratuita = "TRANSFERENCIA GRATUITA DE UN BIEN Y/O SERVICIO PRESTADO GRATUITAMENTE";

    /// <summary>Catálogo 16: valor referencial unitario en operaciones no onerosas.</summary>
    public const string PrecioReferencialGratuito = "02";

    /// <summary>Catálogo 05: tributo que corresponde a cada afectación (código, nombre, código internacional).</summary>
    public static (string Id, string Nombre, string TipoInternacional) Tributo(this Afectacion afectacion) => afectacion switch
    {
        Afectacion.Exonerado => ("9997", "EXO", "VAT"),
        Afectacion.Inafecto => ("9998", "INA", "FRE"),
        _ => (TributoIgv, "IGV", "VAT"),
    };

    /// <summary>Los motivos que acreditan el comprobante completo (todas sus líneas, cantidad total).</summary>
    public static bool EsTotal(this MotivoNotaCredito motivo) =>
        motivo is MotivoNotaCredito.AnulacionOperacion or MotivoNotaCredito.AnulacionErrorRuc or MotivoNotaCredito.DevolucionTotal;

    /// <summary>Los motivos que rebajan el precio sin devolver unidades: no cuentan como cantidad devuelta.</summary>
    public static bool EsDescuento(this MotivoNotaCredito motivo) =>
        motivo is MotivoNotaCredito.DescuentoGlobal or MotivoNotaCredito.DescuentoPorItem;

    /// <summary>Catálogo 51: venta interna.</summary>
    public const string TipoOperacionVentaInterna = "0101";

    /// <summary>Catálogo 07: gravado, operación onerosa.</summary>
    public const string AfectacionGravado = "10";

    /// <summary>Catálogo 05: IGV.</summary>
    public const string TributoIgv = "1000";

    /// <summary>Catálogo 03: unidad (bienes).</summary>
    public const string UnidadBienes = "NIU";

    /// <summary>Catálogo 03: unidad (servicios).</summary>
    public const string UnidadServicios = "ZZ";
}
