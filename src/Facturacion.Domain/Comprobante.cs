namespace Facturacion.Domain;

public sealed class ComprobanteLinea
{
    public int Id { get; private set; }
    public int Orden { get; private set; }
    public string CodigoProducto { get; private set; } = "";
    public string Descripcion { get; private set; } = "";
    public string UnidadMedida { get; private set; } = "";
    public decimal Cantidad { get; private set; }
    /// <summary>Valor unitario sin IGV.</summary>
    public decimal ValorUnitario { get; private set; }
    /// <summary>Precio unitario con IGV.</summary>
    public decimal PrecioUnitario { get; private set; }
    /// <summary>Cantidad × valor unitario, sin IGV.</summary>
    public decimal ValorVenta { get; private set; }
    public decimal Igv { get; private set; }
    public Afectacion Afectacion { get; private set; } = Afectacion.Gravado;
    /// <summary>En una nota de crédito: la línea del comprobante original que se acredita.</summary>
    public int? OrdenOriginal { get; private set; }

    /// <summary>
    /// Se entrega gratis, como bonificación: su valor de venta es el valor referencial y su IGV el que le
    /// correspondería, pero no entran en el total ni se cobran.
    /// </summary>
    public bool Gratuita { get; private set; }

    /// <summary>Catálogo 07: la afectación, o su código de operación gratuita (15, 21 o 31).</summary>
    public string CodigoAfectacion => Gratuita ? Afectacion.CodigoGratuito() : Afectacion.Codigo();

    /// <summary>Lo que se cobra por la línea: valor más IGV, o nada si es gratuita.</summary>
    public decimal Importe => Gratuita ? 0m : ValorVenta + Igv;

    private ComprobanteLinea() { }

    /// <summary>
    /// Valor de venta e IGV de una línea. Lo gravado parte del precio con IGV, que es lo que el cliente ve y paga:
    /// el importe es cantidad × precio y el IGV es lo que falta para llegar a él. Así un precio de S/ 100.00 da
    /// un total de S/ 100.00 y no 100.01, como pasaría redondeando valor e IGV por separado. Si esa diferencia
    /// se alejara del 18 % del valor en un céntimo o más (un precio que no sale de redondear el valor unitario,
    /// o cantidades muy grandes), se calcula el IGV sobre el valor, para no salirse de lo que valida SUNAT.
    /// </summary>
    internal static (decimal ValorVenta, decimal Igv) Montos(
        Afectacion afectacion, decimal cantidad, decimal valorUnitario, decimal precioUnitario)
    {
        var valorVenta = Domain.Montos.Redondear(cantidad * valorUnitario);
        var igvDelValor = afectacion.IgvDe(valorVenta);
        if (afectacion != Afectacion.Gravado)
            return (valorVenta, igvDelValor);

        var igvDelPrecio = Domain.Montos.Redondear(cantidad * precioUnitario) - valorVenta;
        return Math.Abs(igvDelPrecio - valorVenta * Domain.Montos.TasaIgv) < 0.01m
            ? (valorVenta, igvDelPrecio)
            : (valorVenta, igvDelValor);
    }

    /// <summary>
    /// Línea de nota de crédito: copia los datos de la línea original con la cantidad acreditada.
    /// Si con esta nota la línea queda devuelta por completo, sus montos son lo que faltaba acreditar,
    /// no un cálculo nuevo: así la suma de las notas iguala al céntimo a la línea original
    /// (redondear cada nota por separado puede pasarse en un céntimo).
    /// </summary>
    internal static ComprobanteLinea Acreditar(int orden, ComprobanteLinea original, decimal cantidad, Acreditado previo)
    {
        var cierra = previo.Cantidad + cantidad == original.Cantidad;
        var (valorVenta, igv) = cierra
            ? (original.ValorVenta - previo.ValorVenta, original.Igv - previo.Igv)
            : Montos(original.Afectacion, cantidad, original.ValorUnitario, original.PrecioUnitario);
        return new ComprobanteLinea
        {
            Orden = orden,
            OrdenOriginal = original.Orden,
            CodigoProducto = original.CodigoProducto,
            Descripcion = original.Descripcion,
            UnidadMedida = original.UnidadMedida,
            Cantidad = cantidad,
            ValorUnitario = original.ValorUnitario,
            PrecioUnitario = original.PrecioUnitario,
            ValorVenta = valorVenta,
            Igv = igv,
            Afectacion = original.Afectacion,
            Gratuita = original.Gratuita,
        };
    }

    /// <summary>Línea libre de nota de débito: un concepto (intereses, mayor valor...) con su afectación al IGV.</summary>
    internal static ComprobanteLinea Concepto(
        int orden, string descripcion, decimal cantidad, decimal valorUnitario, Afectacion afectacion)
    {
        descripcion = descripcion?.Trim() ?? "";
        if (descripcion.Length == 0)
            throw new DomainException($"Describe el concepto {orden}.");
        if (descripcion.Length > LargoMaximoDescripcion)
            throw new DomainException($"La descripción del concepto {orden} admite hasta {LargoMaximoDescripcion} caracteres.");
        if (cantidad <= 0)
            throw new DomainException($"La cantidad del concepto {orden} debe ser mayor que cero.");
        if (valorUnitario <= 0)
            throw new DomainException($"El importe del concepto {orden} debe ser mayor que cero.");
        if (decimal.Round(valorUnitario, 4) != valorUnitario)
            throw new DomainException($"El importe del concepto {orden} admite hasta 4 decimales.");
        if (!Enum.IsDefined(afectacion))
            throw new DomainException($"Indica si el concepto {orden} es gravado, exonerado o inafecto.");

        var precioUnitario = afectacion.PrecioDesde(valorUnitario);
        var (valorVenta, igv) = Montos(afectacion, cantidad, valorUnitario, precioUnitario);
        return new ComprobanteLinea
        {
            Orden = orden,
            CodigoProducto = "",
            Descripcion = descripcion,
            UnidadMedida = Catalogos.UnidadServicios,
            Cantidad = cantidad,
            ValorUnitario = valorUnitario,
            PrecioUnitario = precioUnitario,
            ValorVenta = valorVenta,
            Igv = igv,
            Afectacion = afectacion,
        };
    }

    /// <summary>
    /// Línea de descuento de una nota de crédito: rebaja un importe (con IGV, lo que paga el cliente)
    /// sin devolver unidades. Va como una unidad de servicio (ZZ) cuyo valor es el descuento sin IGV.
    /// El IGV es la diferencia, así el importe de la línea es exactamente el que se indicó.
    /// </summary>
    /// <param name="original">En un descuento por ítem, la línea que se rebaja; en uno global, nula.</param>
    internal static ComprobanteLinea Descuento(int orden, string descripcion, decimal importe, Afectacion afectacion, ComprobanteLinea? original)
    {
        var gravado = afectacion == Afectacion.Gravado;
        var valorVenta = gravado ? Domain.Montos.Redondear(importe / (1 + Domain.Montos.TasaIgv)) : importe;
        return new ComprobanteLinea
        {
            Orden = orden,
            OrdenOriginal = original?.Orden,
            CodigoProducto = original?.CodigoProducto ?? "",
            Descripcion = descripcion.Length > LargoMaximoDescripcion ? descripcion[..LargoMaximoDescripcion] : descripcion,
            UnidadMedida = Catalogos.UnidadServicios,
            Cantidad = 1,
            ValorUnitario = valorVenta,
            PrecioUnitario = importe,
            ValorVenta = valorVenta,
            Igv = importe - valorVenta,
            Afectacion = afectacion,
        };
    }

    public const int LargoMaximoDescripcion = 250;

    internal static ComprobanteLinea Crear(int orden, Producto producto, decimal cantidad, bool gratuita = false)
    {
        if (cantidad <= 0)
            throw new DomainException($"La cantidad de {producto.Codigo} debe ser mayor que cero.");

        var (valorVenta, igv) = Montos(producto.Afectacion, cantidad, producto.ValorUnitario, producto.PrecioUnitario);
        return new ComprobanteLinea
        {
            Orden = orden,
            CodigoProducto = producto.Codigo,
            Descripcion = producto.Descripcion,
            UnidadMedida = producto.UnidadMedida,
            Cantidad = cantidad,
            ValorUnitario = producto.ValorUnitario,
            PrecioUnitario = producto.PrecioUnitario,
            ValorVenta = valorVenta,
            Igv = igv,
            Afectacion = producto.Afectacion,
            Gratuita = gratuita,
        };
    }
}

/// <summary>
/// Lo ya acreditado de una línea con notas de crédito anteriores: unidades devueltas e importes
/// (devoluciones y descuentos). Un descuento rebaja el importe pero no devuelve unidades.
/// </summary>
public readonly record struct Acreditado(decimal Cantidad, decimal ValorVenta, decimal Igv)
{
    /// <summary>
    /// Lo acreditado por línea del original, según sus notas de crédito vigentes. La clave es el número de
    /// línea del original; los descuentos globales, que no son de ninguna línea, quedan fuera.
    /// </summary>
    public static Dictionary<int, Acreditado> PorLinea(IEnumerable<Comprobante> notas) =>
        notas.Where(n => n.Tipo == TipoComprobante.NotaCredito && n.EstaVigente)
            .SelectMany(n => n.Lineas.Select(l => (Descuento: n.MotivoNota?.EsDescuento() == true, Linea: l)))
            .Where(x => x.Linea.OrdenOriginal is not null)
            .GroupBy(x => x.Linea.OrdenOriginal!.Value)
            .ToDictionary(g => g.Key, g => new Acreditado(
                g.Where(x => !x.Descuento).Sum(x => x.Linea.Cantidad),
                g.Sum(x => x.Linea.ValorVenta),
                g.Sum(x => x.Linea.Igv)));

    public decimal Importe => ValorVenta + Igv;
}

/// <summary>
/// Factura, boleta, nota de crédito o nota de débito. Guarda una copia de los datos del cliente y de los productos
/// tal como estaban al emitir: un comprobante emitido no cambia aunque luego
/// se edite el cliente o el precio del producto.
/// </summary>
public sealed class Comprobante
{
    /// <summary>Desde este total en soles, una boleta debe identificar al comprador.</summary>
    public const decimal LimiteBoletaSinDocumento = 700m;

    public int Id { get; private set; }
    public TipoComprobante Tipo { get; private set; }
    public string Serie { get; private set; } = "";
    public int Correlativo { get; private set; }
    public DateOnly FechaEmision { get; private set; }
    public string Moneda { get; private set; } = "PEN";

    public TipoDocumentoIdentidad ClienteTipoDocumento { get; private set; }
    public string ClienteNumeroDocumento { get; private set; } = "";
    public string ClienteRazonSocial { get; private set; } = "";
    public string? ClienteDireccion { get; private set; }

    public decimal TotalGravado { get; private set; }
    /// <summary>Valor de las líneas exoneradas (sin IGV).</summary>
    public decimal TotalExonerado { get; private set; }
    /// <summary>Valor de las líneas inafectas (sin IGV).</summary>
    public decimal TotalInafecto { get; private set; }
    public decimal TotalIgv { get; private set; }
    public decimal Total { get; private set; }
    /// <summary>Valor referencial de las líneas entregadas gratis (sin IGV). No entra en el total.</summary>
    public decimal TotalGratuito { get; private set; }

    /// <summary>IGV que corresponde a lo gravado entregado gratis: lo asume el vendedor y no entra en el total.</summary>
    public decimal IgvGratuito => _lineas.Where(l => l.Gratuita).Sum(l => l.Igv);

    /// <summary>Solo entrega bienes o servicios gratis: lleva la leyenda de transferencia gratuita.</summary>
    public bool EsGratuito => Total == 0 && TotalGratuito > 0;

    public EstadoSunat Estado { get; private set; } = EstadoSunat.Pendiente;
    /// <summary>XML firmado tal como se enviaría a SUNAT.</summary>
    public string? XmlFirmado { get; private set; }
    /// <summary>DigestValue de la firma. Va en el código QR de la representación impresa.</summary>
    public string? HashFirma { get; private set; }

    /// <summary>Código de la última respuesta de SUNAT (0 = aceptado).</summary>
    public string? CodigoRespuestaSunat { get; private set; }
    public string? DescripcionRespuestaSunat { get; private set; }
    /// <summary>Observaciones del CDR (códigos 4000+), una por línea.</summary>
    public string? ObservacionesSunat { get; private set; }
    /// <summary>Constancia de recepción (CDR) tal como la devolvió SUNAT, en ZIP.</summary>
    public byte[]? Cdr { get; private set; }
    public int IntentosEnvio { get; private set; }
    /// <summary>Cuándo puede reintentarse el envío automático. Nulo: en cuanto se pueda.</summary>
    public DateTimeOffset? ProximoIntento { get; private set; }
    public DateTimeOffset? FechaRespuestaSunat { get; private set; }

    // Solo en notas de crédito y débito: el comprobante que modifican y por qué.
    public int? ReferenciaId { get; private set; }
    public TipoComprobante? ReferenciaTipo { get; private set; }
    public string? ReferenciaNumero { get; private set; }
    public DateOnly? ReferenciaFecha { get; private set; }
    public MotivoNotaCredito? MotivoNota { get; private set; }
    public MotivoNotaDebito? MotivoDebito { get; private set; }
    /// <summary>Explicación del motivo, con palabras del emisor. Va en el XML y en el PDF.</summary>
    public string? SustentoNota { get; private set; }

    public const int LargoMaximoSustento = 250;

    /// <summary>
    /// Hay una comunicación de baja enviada (o por enviar) que SUNAT todavía no resolvió.
    /// Mientras tanto el comprobante no admite notas.
    /// </summary>
    public bool BajaEnCurso { get; private set; }

    /// <summary>
    /// Se informa a SUNAT en un resumen diario (RC, estado 1) y no por su cuenta con sendBill. Solo boletas y sus
    /// notas; se fija al emitirlo según el ajuste de la empresa.
    /// </summary>
    public bool PorResumen { get; private set; }

    /// <summary>Va en un resumen diario que SUNAT todavía no resolvió: no entra en otro.</summary>
    public bool ResumenEnCurso { get; private set; }

    // Solo en facturas sujetas a detracción (SPOT): servicio del catálogo 54, porcentaje, monto y la cuenta del
    // Banco de la Nación que tenía la empresa al emitirla.
    public string? DetraccionCodigo { get; private set; }
    public decimal? DetraccionPorcentaje { get; private set; }
    public decimal? DetraccionMonto { get; private set; }
    public string? DetraccionCuenta { get; private set; }

    /// <summary>
    /// En un comprobante en dólares, el tipo de cambio venta del día en que se emitió (en una nota, el del comprobante
    /// que modifica). Null en soles, o si al emitir no había tipo de cambio registrado.
    /// </summary>
    public decimal? TipoCambio { get; private set; }

    /// <summary>
    /// Un monto del comprobante en soles: igual si va en soles; en dólares, con su tipo de cambio. Null si no tiene.
    /// </summary>
    public decimal? EnSoles(decimal monto) =>
        Moneda == Monedas.Soles ? monto : TipoCambio is { } tc ? Montos.Redondear(monto * tc) : null;

    /// <summary>La detracción en la moneda del comprobante: en dólares, el monto en soles al tipo de cambio.</summary>
    public decimal DetraccionEnMoneda =>
        DetraccionMonto is not { } monto ? 0m
        : Moneda == Monedas.Soles ? monto
        : Montos.Redondear(monto / TipoCambio!.Value);

    /// <summary>Solo las facturas indican forma de pago; las demás quedan al contado.</summary>
    public FormaPago FormaPago { get; private set; } = FormaPago.Contado;

    /// <summary>Más cuotas que estas no tienen sentido en una venta de esta escala.</summary>
    public const int MaximoCuotas = 24;

    /// <summary>Tras estos intentos fallidos el envío automático se detiene y el comprobante pasa a Error.</summary>
    public const int MaximoIntentos = 10;

    private readonly List<ComprobanteLinea> _lineas = [];
    public IReadOnlyList<ComprobanteLinea> Lineas => _lineas;

    private readonly List<ComprobanteCuota> _cuotas = [];
    /// <summary>En una factura al crédito, sus cuotas por número.</summary>
    public IReadOnlyList<ComprobanteCuota> Cuotas => _cuotas;

    /// <summary>
    /// Monto neto pendiente de pago: lo que el cliente le paga al vendedor después, es decir el total menos la
    /// detracción, que deposita en el Banco de la Nación. Las cuotas suman exactamente esto.
    /// </summary>
    /// <remarks>En una nota de ajuste de cuotas (motivo 13), lo que suman sus cuotas: la nota no lleva importes.</remarks>
    public decimal MontoPendiente => MotivoNota == MotivoNotaCredito.AjusteCuotas
        ? _cuotas.Sum(q => q.Monto)
        : Total - DetraccionEnMoneda;

    /// <summary>Número completo, por ejemplo F001-123.</summary>
    public string Numero => $"{Serie}-{Correlativo}";

    private Comprobante() { }

    public static Comprobante Emitir(
        Serie serie,
        Cliente cliente,
        DateOnly fechaEmision,
        IReadOnlyCollection<(Producto Producto, decimal Cantidad)> items,
        decimal? tipoCambio = null) =>
        Emitir(serie, cliente, fechaEmision, items.Select(i => (i.Producto, i.Cantidad, false)).ToList(), tipoCambio);

    /// <param name="items">Cada producto con su cantidad y si se entrega gratis (bonificación).</param>
    public static Comprobante Emitir(
        Serie serie,
        Cliente cliente,
        DateOnly fechaEmision,
        IReadOnlyCollection<(Producto Producto, decimal Cantidad, bool Gratuita)> items,
        decimal? tipoCambio = null)
    {
        if (items.Count == 0)
            throw new DomainException("El comprobante debe tener al menos un producto.");
        if (serie.Tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito)
            throw new DomainException("Una nota de crédito o débito se emite desde el comprobante que modifica.");

        if (serie.Tipo == TipoComprobante.Factura && cliente.TipoDocumento != TipoDocumentoIdentidad.Ruc)
            throw new DomainException("Una factura solo puede emitirse a un cliente con RUC.");

        // La moneda del comprobante es la de sus productos: no se mezclan soles y dólares.
        var monedas = items.Select(i => i.Producto.Moneda).Distinct().ToList();
        if (monedas.Count > 1)
            throw new DomainException(
                "Un comprobante va en una sola moneda: no mezcles productos en soles y en dólares. Emite uno por cada moneda.");
        var moneda = monedas[0];

        var comprobante = new Comprobante
        {
            Tipo = serie.Tipo,
            Serie = serie.Codigo,
            FechaEmision = fechaEmision,
            Moneda = moneda,
            ClienteTipoDocumento = cliente.TipoDocumento,
            ClienteNumeroDocumento = cliente.NumeroDocumento,
            ClienteRazonSocial = cliente.RazonSocial,
            ClienteDireccion = cliente.Direccion,
            TipoCambio = moneda == Monedas.Soles ? null : tipoCambio,
        };

        var orden = 1;
        foreach (var (producto, cantidad, gratuita) in items)
            comprobante._lineas.Add(ComprobanteLinea.Crear(orden++, producto, cantidad, gratuita));

        comprobante.SumarTotales();

        if (serie.Tipo == TipoComprobante.Boleta && cliente.TipoDocumento == TipoDocumentoIdentidad.SinDocumento)
        {
            // El límite es en soles: una boleta en dólares se compara con su tipo de cambio.
            if (comprobante.EnSoles(comprobante.Total) is not { } enSoles)
                throw new DomainException(
                    "Una boleta en dólares sin documento se compara en soles con el límite de "
                    + $"S/ {LimiteBoletaSinDocumento:0}, y no hay tipo de cambio para el {fechaEmision:dd/MM/yyyy}. "
                    + "Regístralo en Empresa o identifica al comprador con DNI o RUC.");
            if (enSoles > LimiteBoletaSinDocumento)
                throw new DomainException(
                    $"Una boleta mayor a S/ {LimiteBoletaSinDocumento:0} debe identificar al comprador con DNI o RUC"
                    + (moneda == Monedas.Soles
                        ? "."
                        : $": {Montos.Formato(comprobante.Total, moneda)} al tipo de cambio {Domain.TipoCambio.Formato(comprobante.TipoCambio!.Value)} son {Montos.Formato(enSoles, Monedas.Soles)}."));
        }

        // El correlativo se toma al final, para no consumir números si algo falla.
        comprobante.Correlativo = serie.SiguienteCorrelativo();
        return comprobante;
    }

    /// <summary>
    /// Emite una nota de crédito sobre un comprobante aceptado por SUNAT.
    /// Los motivos de anulación o devolución total acreditan todo el comprobante y solo caben si no hubo
    /// notas antes; la devolución por ítem acredita cantidades hasta lo que falta devolver de cada línea.
    /// Los descuentos rebajan un importe: uno global, del comprobante entero; uno por ítem, de cada línea
    /// indicada. Ninguna nota acredita más de lo que queda del original (ni de la línea) tras las anteriores.
    /// </summary>
    /// <param name="notasPrevias">Notas de crédito ya emitidas sobre el original (las rechazadas no cuentan).</param>
    /// <param name="items">Solo para devolución por ítem: número de línea del original y cantidad a devolver.</param>
    /// <param name="descuentoGlobal">Solo para descuento global: importe con IGV que se rebaja.</param>
    /// <param name="descuentos">Solo para descuento por ítem: número de línea del original e importe con IGV.</param>
    public static Comprobante EmitirNotaCredito(
        Serie serie,
        Comprobante original,
        IReadOnlyCollection<Comprobante> notasPrevias,
        MotivoNotaCredito motivo,
        string sustento,
        DateOnly fechaEmision,
        IReadOnlyCollection<(int Orden, decimal Cantidad)> items,
        decimal? descuentoGlobal = null,
        IReadOnlyCollection<(int Orden, decimal Importe)>? descuentos = null,
        IReadOnlyList<(decimal Monto, DateOnly Vencimiento)>? cuotas = null)
    {
        ValidarNota(serie, original, TipoComprobante.NotaCredito, fechaEmision);
        if (!Enum.IsDefined(motivo))
            throw new DomainException("El motivo de la nota de crédito no es válido.");
        if (motivo == MotivoNotaCredito.AnulacionErrorRuc && original.Tipo != TipoComprobante.Factura)
            throw new DomainException("La anulación por error en el RUC solo aplica a facturas.");
        // SUNAT los acepta sobre boletas, pero con la observación 4367: los tipos 04, 05 y 08 no deberían vincularse a una boleta.
        if (motivo.EsDescuento() && original.Tipo != TipoComprobante.Factura)
            throw new DomainException(
                "Los descuentos por nota de crédito solo aplican a facturas. En una boleta, devuelve los ítems o anula la operación.");
        sustento = ValidarSustento(sustento, "nota de crédito");

        // Solo restan las notas de crédito: una nota de débito agrega conceptos, no cambia lo vendido.
        var vigentes = notasPrevias
            .Where(n => n.Tipo == TipoComprobante.NotaCredito && n.EstaVigente && n.ReferenciaId == original.Id)
            .ToList();
        var acreditado = Acreditado.PorLinea(vigentes);
        var saldo = original.Total - vigentes.Sum(n => n.Total);

        var nota = new Comprobante
        {
            Tipo = TipoComprobante.NotaCredito,
            Serie = serie.Codigo,
            FechaEmision = fechaEmision,
            Moneda = original.Moneda,
            ClienteTipoDocumento = original.ClienteTipoDocumento,
            ClienteNumeroDocumento = original.ClienteNumeroDocumento,
            ClienteRazonSocial = original.ClienteRazonSocial,
            ClienteDireccion = original.ClienteDireccion,
            ReferenciaId = original.Id,
            ReferenciaTipo = original.Tipo,
            ReferenciaNumero = original.Numero,
            ReferenciaFecha = original.FechaEmision,
            TipoCambio = original.TipoCambio,
            MotivoNota = motivo,
            SustentoNota = sustento,
        };

        if (motivo != MotivoNotaCredito.DevolucionPorItem && items.Count > 0)
            throw new DomainException("Solo la devolución por ítem lleva cantidades a devolver.");
        if (motivo != MotivoNotaCredito.DescuentoGlobal && descuentoGlobal is not null)
            throw new DomainException("Solo el descuento global lleva un importe para todo el comprobante.");
        if (motivo != MotivoNotaCredito.DescuentoPorItem && descuentos is { Count: > 0 })
            throw new DomainException("Solo el descuento por ítem lleva importes por línea.");
        if (motivo != MotivoNotaCredito.AjusteCuotas && cuotas is { Count: > 0 })
            throw new DomainException("Solo el ajuste de montos y fechas de pago lleva cuotas.");

        if (motivo == MotivoNotaCredito.AjusteCuotas)
        {
            // No acredita nada: cambia el cronograma de lo que falta cobrar. Va con importes en cero.
            if (original.Tipo != TipoComprobante.Factura || original.FormaPago != FormaPago.Credito)
                throw new DomainException($"El ajuste de montos y fechas de pago solo aplica a facturas al crédito; {original.Numero} es al contado.");
            var porCobrar = Cobranza.PorCobrar(original, notasPrevias);
            if (porCobrar <= 0)
                throw new DomainException($"De {original.Numero} ya no queda nada por cobrar: no hay cuotas que ajustar.");
            nota._lineas.Add(ComprobanteLinea.Descuento(
                1, $"Ajuste de montos y fechas de pago de {original.Numero}", 0m, original.Lineas[0].Afectacion, null));
            nota.SumarTotales();
            nota.FijarCuotas(cuotas ?? [], porCobrar, $", lo que falta cobrar de {original.Numero}.");
            nota.Correlativo = serie.SiguienteCorrelativo();
            return nota;
        }

        if (motivo == MotivoNotaCredito.DescuentoGlobal)
        {
            var importe = ValidarImporte(descuentoGlobal, "del descuento");
            // Lo entregado gratis no se cobró: no hay qué descontarle.
            var afectaciones = original.Lineas.Where(l => !l.Gratuita).Select(l => l.Afectacion).Distinct().ToList();
            if (afectaciones.Count == 0)
                throw new DomainException($"{original.Numero} se entregó gratis: no hay importe que descontar.");
            if (afectaciones.Count != 1)
                throw new DomainException(
                    $"{original.Numero} mezcla líneas gravadas e inafectas: descuenta cada línea con un descuento por ítem.");
            if (importe >= saldo)
                throw new DomainException(saldo <= 0
                    ? $"{original.Numero} ya fue acreditado por completo."
                    : $"El descuento debe ser menor que lo que queda de {original.Numero} ({Montos.Formato(saldo, original.Moneda)}). "
                      + "Para acreditarlo todo, anula la operación o devuelve lo que falta.");
            nota._lineas.Add(ComprobanteLinea.Descuento(1, $"Descuento global sobre {original.Numero}", importe, afectaciones[0], null));
        }
        else if (motivo == MotivoNotaCredito.DescuentoPorItem)
        {
            if (descuentos is not { Count: > 0 })
                throw new DomainException("Indica a qué ítems se aplica el descuento y por cuánto.");
            if (descuentos.Select(d => d.Orden).Distinct().Count() != descuentos.Count)
                throw new DomainException("Cada ítem del comprobante puede aparecer una sola vez en la nota.");

            var orden = 1;
            foreach (var (ordenOriginal, importeLinea) in descuentos.OrderBy(d => d.Orden))
            {
                var linea = original.Lineas.SingleOrDefault(l => l.Orden == ordenOriginal)
                    ?? throw new DomainException($"{original.Numero} no tiene ítem {ordenOriginal}.");
                if (linea.Gratuita)
                    throw new DomainException($"{linea.CodigoProducto} se entregó gratis: no hay importe que descontar.");
                var importe = ValidarImporte(importeLinea, $"del descuento de {linea.CodigoProducto}");
                var queda = linea.ValorVenta + linea.Igv - acreditado.GetValueOrDefault(linea.Orden).Importe;
                if (importe >= queda)
                    throw new DomainException(queda <= 0
                        ? $"{linea.CodigoProducto} ya fue acreditado por completo."
                        : $"El descuento de {linea.CodigoProducto} debe ser menor que lo que queda de la línea ({Montos.Formato(queda, original.Moneda)}). "
                          + "Para acreditarla entera, devuélvela.");
                nota._lineas.Add(ComprobanteLinea.Descuento(orden++, $"Descuento: {linea.Descripcion}", importe, linea.Afectacion, linea));
            }
        }
        else if (motivo.EsTotal())
        {
            var acreditan = vigentes.Where(n => n.MotivoNota != MotivoNotaCredito.AjusteCuotas).ToList();
            if (acreditan.Count > 0)
                throw new DomainException(
                    $"{original.Numero} ya tiene notas de crédito ({string.Join(", ", acreditan.Select(n => n.Numero))}). "
                    + "Usa devolución por ítem para acreditar lo que falta.");
            foreach (var linea in original.Lineas)
                nota._lineas.Add(ComprobanteLinea.Acreditar(linea.Orden, linea, linea.Cantidad, default));
        }
        else
        {
            if (items.Count == 0)
                throw new DomainException("Indica qué ítems y cuántas unidades se devuelven.");
            if (items.Select(i => i.Orden).Distinct().Count() != items.Count)
                throw new DomainException("Cada ítem del comprobante puede aparecer una sola vez en la nota.");

            var orden = 1;
            foreach (var (ordenOriginal, cantidad) in items.OrderBy(i => i.Orden))
            {
                var linea = original.Lineas.SingleOrDefault(l => l.Orden == ordenOriginal)
                    ?? throw new DomainException($"{original.Numero} no tiene ítem {ordenOriginal}.");
                if (cantidad <= 0)
                    throw new DomainException($"La cantidad a devolver de {linea.CodigoProducto} debe ser mayor que cero.");
                var previo = acreditado.GetValueOrDefault(linea.Orden);
                var disponible = linea.Cantidad - previo.Cantidad;
                if (cantidad > disponible)
                    throw new DomainException(disponible == 0
                        ? $"{linea.CodigoProducto} ya fue devuelto por completo."
                        : $"De {linea.CodigoProducto} solo quedan {disponible:0.####} por devolver.");
                var acreditada = ComprobanteLinea.Acreditar(orden++, linea, cantidad, previo);
                // Con descuentos previos en la línea, devolver unidades a precio completo podría pasarse de lo cobrado.
                if (acreditada.ValorVenta + acreditada.Igv > linea.ValorVenta + linea.Igv - previo.Importe)
                    throw new DomainException(
                        $"{linea.CodigoProducto} tuvo un descuento: devolver {cantidad:0.####} a precio completo supera lo que queda de la línea "
                        + $"({Montos.Formato(linea.ValorVenta + linea.Igv - previo.Importe, original.Moneda)}). Devuelve todo lo que falta, que acredita solo ese saldo.");
                if (!acreditada.Gratuita && acreditada.ValorVenta + acreditada.Igv <= 0)
                    throw new DomainException($"De {linea.CodigoProducto} ya no queda importe por acreditar.");
                nota._lineas.Add(acreditada);
            }
        }

        nota.SumarTotales();
        if (nota.Total > saldo)
            throw new DomainException(
                $"La nota acredita {Montos.Formato(nota.Total, original.Moneda)} y de {original.Numero} solo quedan {Montos.Formato(saldo, original.Moneda)} por acreditar.");
        nota.Correlativo = serie.SiguienteCorrelativo();
        return nota;
    }

    /// <summary>
    /// Emite una nota de débito sobre un comprobante aceptado por SUNAT: cobra conceptos nuevos
    /// (intereses por mora, un mayor valor, penalidades u otros) que se suman a lo ya facturado.
    /// Cada concepto indica si lleva IGV; el sistema no lo decide por el emisor.
    /// </summary>
    public static Comprobante EmitirNotaDebito(
        Serie serie,
        Comprobante original,
        MotivoNotaDebito motivo,
        string sustento,
        DateOnly fechaEmision,
        IReadOnlyCollection<(string Descripcion, decimal Cantidad, decimal ValorUnitario, Afectacion Afectacion)> conceptos)
    {
        ValidarNota(serie, original, TipoComprobante.NotaDebito, fechaEmision);
        if (!Enum.IsDefined(motivo))
            throw new DomainException("El motivo de la nota de débito no es válido.");
        sustento = ValidarSustento(sustento, "nota de débito");
        if (conceptos.Count == 0)
            throw new DomainException("Agrega al menos un concepto a cobrar.");

        var nota = new Comprobante
        {
            Tipo = TipoComprobante.NotaDebito,
            Serie = serie.Codigo,
            FechaEmision = fechaEmision,
            Moneda = original.Moneda,
            ClienteTipoDocumento = original.ClienteTipoDocumento,
            ClienteNumeroDocumento = original.ClienteNumeroDocumento,
            ClienteRazonSocial = original.ClienteRazonSocial,
            ClienteDireccion = original.ClienteDireccion,
            ReferenciaId = original.Id,
            ReferenciaTipo = original.Tipo,
            ReferenciaNumero = original.Numero,
            ReferenciaFecha = original.FechaEmision,
            TipoCambio = original.TipoCambio,
            MotivoDebito = motivo,
            SustentoNota = sustento,
        };

        var orden = 1;
        foreach (var (descripcion, cantidad, valorUnitario, afectacion) in conceptos)
            nota._lineas.Add(ComprobanteLinea.Concepto(orden++, descripcion, cantidad, valorUnitario, afectacion));

        nota.SumarTotales();
        nota.Correlativo = serie.SiguienteCorrelativo();
        return nota;
    }

    /// <summary>Reglas comunes a las notas de crédito y débito.</summary>
    private static void ValidarNota(Serie serie, Comprobante original, TipoComprobante tipoNota, DateOnly fechaEmision)
    {
        var nombre = tipoNota == TipoComprobante.NotaCredito ? "nota de crédito" : "nota de débito";
        if (original.Tipo is not (TipoComprobante.Factura or TipoComprobante.Boleta))
            throw new DomainException($"Una {nombre} solo modifica facturas o boletas.");
        if (serie.Tipo != tipoNota)
            throw new DomainException($"La serie {serie.Codigo} no es de notas de {(tipoNota == TipoComprobante.NotaCredito ? "crédito" : "débito")}.");
        // SUNAT exige que la serie de la nota empiece con la misma letra que la del comprobante: F con F, B con B.
        if (serie.Codigo[0] != original.Serie[0])
            throw new DomainException(
                $"La nota de {original.Numero} debe ir en una serie que empiece con {original.Serie[0]}, no en {serie.Codigo}.");
        if (original.Estado != EstadoSunat.Aceptado)
            throw new DomainException(
                $"Solo se emite una {nombre} sobre un comprobante aceptado por SUNAT; {original.Numero} está {original.Estado}.");
        if (original.BajaEnCurso)
            throw new DomainException(
                $"{original.Numero} tiene una comunicación de baja en curso; no admite notas mientras SUNAT no la resuelva.");
        if (fechaEmision < original.FechaEmision)
            throw new DomainException("La nota no puede tener fecha anterior al comprobante que modifica.");
    }

    /// <summary>Cuenta ante SUNAT: no fue rechazado ni dado de baja.</summary>
    public bool EstaVigente => Estado is not (EstadoSunat.Rechazado or EstadoSunat.Anulado);

    internal void IniciarBaja() => BajaEnCurso = true;

    internal void ConfirmarBaja()
    {
        Estado = EstadoSunat.Anulado;
        BajaEnCurso = false;
    }

    internal void RevertirBaja() => BajaEnCurso = false;

    /// <summary>
    /// Marca una boleta (o nota de boleta) recién emitida para informarla en el resumen diario en lugar de enviarla sola.
    /// </summary>
    public void InformarPorResumen()
    {
        if (Serie[0] != 'B')
            throw new DomainException($"Solo las boletas y sus notas se informan en el resumen diario; {Numero} no.");
        if (Estado != EstadoSunat.Pendiente || IntentosEnvio > 0)
            throw new DomainException($"{Numero} ya fue enviado a SUNAT: no puede pasar al resumen diario.");
        PorResumen = true;
    }

    /// <summary>Aplica el ajuste de la empresa al emitir: las boletas y sus notas pueden ir al resumen diario.</summary>
    public void AplicarModoEnvio(ModoEnvioBoletas modo)
    {
        if (modo == ModoEnvioBoletas.ResumenDiario && Serie[0] == 'B')
            InformarPorResumen();
    }

    /// <summary>Puede ir en un resumen nuevo: pendiente o en error tras un resumen fallido, y sin otro resumen en curso.</summary>
    public bool PorInformarEnResumen => PorResumen && !ResumenEnCurso && Estado is EstadoSunat.Pendiente or EstadoSunat.Error;

    internal void IncluirEnResumen(string identificador)
    {
        if (!PorResumen)
            throw new DomainException($"{Numero} se envía por su cuenta, no en el resumen diario.");
        if (ResumenEnCurso)
            throw new DomainException($"{Numero} ya va en un resumen diario en curso.");
        if (Estado is not (EstadoSunat.Pendiente or EstadoSunat.Error))
            throw new DomainException($"{Numero} ya tiene respuesta definitiva de SUNAT (estado {Estado}).");
        ResumenEnCurso = true;
        Estado = EstadoSunat.Pendiente;
        DescripcionRespuestaSunat = $"Va en el resumen diario {identificador}.";
        ProximoIntento = null;
    }

    /// <summary>SUNAT aceptó el resumen: el comprobante queda informado y guarda la constancia del resumen.</summary>
    internal void ConfirmarResumen(string identificador, ResultadoEnvio resultado, DateTimeOffset ahora)
    {
        ResumenEnCurso = false;
        Estado = EstadoSunat.Aceptado;
        CodigoRespuestaSunat = resultado.Codigo;
        DescripcionRespuestaSunat = Recortar($"Informado en el resumen diario {identificador}. {resultado.Descripcion}", 1000);
        ObservacionesSunat = resultado.Observaciones.Count == 0 ? null : string.Join('\n', resultado.Observaciones);
        Cdr = resultado.Cdr;
        FechaRespuestaSunat = ahora;
        ProximoIntento = null;
    }

    /// <summary>
    /// El resumen no se completó (rechazado o sin respuesta): el comprobante queda en Error, fuera de todo resumen,
    /// y puede ir en uno nuevo cuando se corrija la causa.
    /// </summary>
    internal void FallarResumen(string identificador, string? codigo, string descripcion, DateTimeOffset ahora)
    {
        ResumenEnCurso = false;
        Estado = EstadoSunat.Error;
        CodigoRespuestaSunat = codigo;
        DescripcionRespuestaSunat = Recortar($"El resumen diario {identificador} no se completó: {descripcion}", 1000);
        FechaRespuestaSunat = ahora;
        ProximoIntento = null;
    }

    private static decimal ValidarImporte(decimal? importe, string de)
    {
        if (importe is not { } valor || valor <= 0)
            throw new DomainException($"El importe {de} debe ser mayor que cero.");
        if (decimal.Round(valor, 2) != valor)
            throw new DomainException($"El importe {de} admite hasta 2 decimales.");
        return valor;
    }

    private static string ValidarSustento(string? sustento, string nombre)
    {
        sustento = sustento?.Trim() ?? "";
        if (sustento.Length == 0)
            throw new DomainException($"Explica el motivo de la {nombre}.");
        if (sustento.Length > LargoMaximoSustento)
            throw new DomainException($"El sustento admite hasta {LargoMaximoSustento} caracteres.");
        return sustento;
    }

    /// <summary>Los totales se suman desde las líneas ya redondeadas, como valida SUNAT.</summary>
    private void SumarTotales()
    {
        // Lo entregado gratis va aparte: no se cobra, así que no entra en las operaciones ni en el total.
        var cobradas = _lineas.Where(l => !l.Gratuita).ToList();
        TotalGravado = cobradas.Where(l => l.Afectacion == Afectacion.Gravado).Sum(l => l.ValorVenta);
        TotalExonerado = cobradas.Where(l => l.Afectacion == Afectacion.Exonerado).Sum(l => l.ValorVenta);
        TotalInafecto = cobradas.Where(l => l.Afectacion == Afectacion.Inafecto).Sum(l => l.ValorVenta);
        TotalIgv = cobradas.Sum(l => l.Igv);
        Total = TotalGravado + TotalExonerado + TotalInafecto + TotalIgv;
        TotalGratuito = _lineas.Where(l => l.Gratuita).Sum(l => l.ValorVenta);
    }

    /// <summary>
    /// Marca la factura como sujeta a detracción por un servicio del Anexo 3. Va antes de generar el XML: la
    /// detracción cambia el tipo de operación, agrega una leyenda y los datos del depósito.
    /// </summary>
    public void SujetarADetraccion(string codigo, string? cuenta)
    {
        if (XmlFirmado is not null)
            throw new InvalidOperationException($"{Numero} ya está firmado: la detracción se indica antes.");
        if (Tipo != TipoComprobante.Factura)
            throw new DomainException("Solo las facturas indican detracción.");
        var servicio = Detracciones.Buscar(codigo)
            ?? throw new DomainException($"El código {codigo} no es un servicio sujeto a detracción que el sistema maneje.");
        // La detracción se deposita en soles: en dólares, el total se convierte con el tipo de cambio del día.
        var totalEnSoles = EnSoles(Total) ?? throw new DomainException(
            $"Una factura en dólares calcula la detracción en soles, y no hay tipo de cambio para el {FechaEmision:dd/MM/yyyy}. "
            + "Regístralo en Empresa.");
        if (totalEnSoles <= Detracciones.MontoMinimo)
            throw new DomainException($"La detracción se aplica a operaciones de más de S/ {Detracciones.MontoMinimo:0.00}"
                + (Moneda == Monedas.Soles ? "." : $": {Montos.Formato(Total, Moneda)} al tipo de cambio {Domain.TipoCambio.Formato(TipoCambio!.Value)} son {Montos.Formato(totalEnSoles, Monedas.Soles)}."));
        if (string.IsNullOrWhiteSpace(cuenta))
            throw new DomainException("Registra primero la cuenta de detracciones de la empresa en el Banco de la Nación.");

        DetraccionCodigo = servicio.Codigo;
        DetraccionPorcentaje = servicio.Porcentaje;
        DetraccionMonto = Detracciones.MontoDe(totalEnSoles, servicio);
        DetraccionCuenta = Detracciones.NormalizarCuenta(cuenta);
    }

    public bool SujetoADetraccion => DetraccionCodigo is not null;

    /// <summary>
    /// Vende al crédito en cuotas. Va antes de generar el XML y después de la detracción, porque las cuotas suman
    /// el monto neto pendiente, que ya la descuenta.
    /// </summary>
    public void VenderAlCredito(IReadOnlyList<(decimal Monto, DateOnly Vencimiento)> cuotas)
    {
        if (XmlFirmado is not null)
            throw new InvalidOperationException($"{Numero} ya está firmado: la forma de pago se indica antes.");
        if (Tipo != TipoComprobante.Factura)
            throw new DomainException("Solo las facturas se venden al crédito en cuotas.");
        FijarCuotas(cuotas, MontoPendiente,
            SujetoADetraccion ? ", el total menos la detracción." : ", el total de la factura.");
    }

    /// <summary>Valida y guarda las cuotas: montos con dos decimales, vencimientos crecientes y una suma exacta.</summary>
    private void FijarCuotas(IReadOnlyList<(decimal Monto, DateOnly Vencimiento)> cuotas, decimal esperado, string queEs)
    {
        if (cuotas.Count is 0 or > MaximoCuotas)
            throw new DomainException($"Una venta al crédito lleva de 1 a {MaximoCuotas} cuotas.");

        for (var i = 0; i < cuotas.Count; i++)
        {
            var (monto, vencimiento) = cuotas[i];
            if (monto <= 0 || Montos.Redondear(monto) != monto)
                throw new DomainException($"La cuota {i + 1} debe ser mayor que cero y tener como máximo dos decimales.");
            if (vencimiento <= FechaEmision)
                throw new DomainException($"La cuota {i + 1} debe vencer después de la fecha de emisión.");
            if (i > 0 && vencimiento <= cuotas[i - 1].Vencimiento)
                throw new DomainException("Cada cuota debe vencer después de la anterior.");
        }

        var suma = cuotas.Sum(c => c.Monto);
        if (suma != esperado)
            throw new DomainException(
                $"Las cuotas suman {Montos.Formato(suma, Moneda)} y deben sumar {Montos.Formato(esperado, Moneda)}{queEs}");

        FormaPago = FormaPago.Credito;
        _cuotas.Clear();
        _cuotas.AddRange(cuotas.Select((c, i) => new ComprobanteCuota(i + 1, c.Monto, c.Vencimiento)));
    }

    /// <summary>Registra que el cliente pagó una cuota. Solo lleva la cuenta del sistema: SUNAT no se entera.</summary>
    public void CobrarCuota(int numero, DateOnly fecha)
    {
        var cuota = CuotaPorCobrar(numero);
        if (cuota.Cobrada)
            throw new DomainException($"La cuota {numero} de {Numero} ya está cobrada.");
        if (fecha < FechaEmision)
            throw new DomainException("La fecha de cobro no puede ser anterior a la emisión de la factura.");
        cuota.Cobrar(fecha);
    }

    /// <summary>Deshace un cobro registrado por error.</summary>
    public void AnularCobroCuota(int numero)
    {
        var cuota = CuotaPorCobrar(numero);
        if (!cuota.Cobrada)
            throw new DomainException($"La cuota {numero} de {Numero} no está cobrada.");
        cuota.AnularCobro();
    }

    private ComprobanteCuota CuotaPorCobrar(int numero)
    {
        if (FormaPago != FormaPago.Credito)
            throw new DomainException($"{Numero} es al contado: no tiene cuotas.");
        if (Estado is EstadoSunat.Rechazado or EstadoSunat.Anulado)
            throw new DomainException($"{Numero} fue {(Estado == EstadoSunat.Rechazado ? "rechazada" : "dada de baja")}: no hay nada que cobrar.");
        return _cuotas.SingleOrDefault(c => c.Numero == numero)
            ?? throw new DomainException($"{Numero} no tiene una cuota {numero}.");
    }

    public void RegistrarFirma(string xmlFirmado, string hash)
    {
        XmlFirmado = xmlFirmado;
        HashFirma = hash;
    }

    /// <summary>
    /// Registra la respuesta de SUNAT a un envío. Solo un comprobante pendiente puede enviarse:
    /// uno aceptado o rechazado ya tiene su respuesta definitiva.
    /// </summary>
    public void RegistrarEnvio(ResultadoEnvio resultado, DateTimeOffset ahora)
    {
        if (Estado != EstadoSunat.Pendiente)
            throw new DomainException($"El comprobante {Numero} ya fue enviado a SUNAT (estado {Estado}).");
        if (PorResumen)
            throw new DomainException($"{Numero} se informa a SUNAT en el resumen diario, no por su cuenta.");

        IntentosEnvio++;
        CodigoRespuestaSunat = resultado.Codigo;
        DescripcionRespuestaSunat = Recortar(resultado.Descripcion, 1000);
        FechaRespuestaSunat = ahora;

        switch (resultado.Tipo)
        {
            case TipoResultadoEnvio.Aceptado:
                Estado = EstadoSunat.Aceptado;
                ObservacionesSunat = resultado.Observaciones.Count == 0 ? null : string.Join('\n', resultado.Observaciones);
                Cdr = resultado.Cdr;
                ProximoIntento = null;
                break;
            case TipoResultadoEnvio.Rechazado:
                Estado = EstadoSunat.Rechazado;
                Cdr = resultado.Cdr;
                ProximoIntento = null;
                break;
            case TipoResultadoEnvio.Error:
                Estado = EstadoSunat.Error;
                ProximoIntento = null;
                break;
            case TipoResultadoEnvio.FalloTemporal when IntentosEnvio >= MaximoIntentos:
                Estado = EstadoSunat.Error;
                DescripcionRespuestaSunat = Recortar(
                    $"Sin respuesta de SUNAT tras {IntentosEnvio} intentos. Último error: {resultado.Descripcion}", 1000);
                ProximoIntento = null;
                break;
            case TipoResultadoEnvio.FalloTemporal:
                // Espera creciente: 1, 2, 4, 8... minutos, como máximo una hora.
                ProximoIntento = ahora.AddMinutes(Math.Min(Math.Pow(2, IntentosEnvio - 1), 60));
                break;
        }
    }

    /// <summary>
    /// Registra el CDR obtenido al consultar a SUNAT (getStatusCdr). Sirve para resolver un comprobante
    /// en Error o Pendiente cuyo destino real se desconoce: por ejemplo, SUNAT lo recibió pero la
    /// respuesta se perdió, y al reenviarlo contestó "registrado previamente" (1033).
    /// No cuenta como intento de envío.
    /// </summary>
    public void RegistrarConsulta(ResultadoEnvio resultado, DateTimeOffset ahora)
    {
        if (Estado is not (EstadoSunat.Pendiente or EstadoSunat.Error))
            throw new DomainException($"El comprobante {Numero} ya tiene respuesta definitiva de SUNAT (estado {Estado}).");
        if (resultado.Cdr is null || resultado.Tipo is not (TipoResultadoEnvio.Aceptado or TipoResultadoEnvio.Rechazado))
            throw new ArgumentException("Solo se registra una consulta que trajo el CDR.", nameof(resultado));
        // El CDR debe ser de este comprobante: nunca se guarda la constancia de otro número.
        if (resultado.Referencia is not null && resultado.Referencia != Numero)
            throw new DomainException($"SUNAT devolvió el CDR de {resultado.Referencia}, no el de {Numero}. No se registró.");

        Estado = resultado.Tipo == TipoResultadoEnvio.Aceptado ? EstadoSunat.Aceptado : EstadoSunat.Rechazado;
        CodigoRespuestaSunat = resultado.Codigo;
        DescripcionRespuestaSunat = Recortar(resultado.Descripcion, 1000);
        ObservacionesSunat = resultado.Observaciones.Count == 0 ? null : string.Join('\n', resultado.Observaciones);
        Cdr = resultado.Cdr;
        FechaRespuestaSunat = ahora;
        ProximoIntento = null;
    }

    private static string Recortar(string texto, int maximo) => texto.Length <= maximo ? texto : texto[..maximo];

    /// <summary>Nombre de archivo que exige SUNAT: RUC-TIPO-SERIE-CORRELATIVO.</summary>
    public string NombreArchivo(string rucEmisor) => $"{rucEmisor}-{Tipo.Codigo()}-{Serie}-{Correlativo}";
}
