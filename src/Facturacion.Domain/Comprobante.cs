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
    /// <summary>En una nota de crédito: la línea del comprobante original que se acredita.</summary>
    public int? OrdenOriginal { get; private set; }

    private ComprobanteLinea() { }

    /// <summary>
    /// Línea de nota de crédito: copia los datos de la línea original con la cantidad acreditada.
    /// Si con esta nota la línea queda devuelta por completo, sus montos son lo que faltaba acreditar,
    /// no un cálculo nuevo: así la suma de las notas iguala al céntimo a la línea original
    /// (redondear cada nota por separado puede pasarse en un céntimo).
    /// </summary>
    internal static ComprobanteLinea Acreditar(int orden, ComprobanteLinea original, decimal cantidad, Acreditado previo)
    {
        var cierra = previo.Cantidad + cantidad == original.Cantidad;
        var valorVenta = cierra
            ? original.ValorVenta - previo.ValorVenta
            : Montos.Redondear(cantidad * original.ValorUnitario);
        var igv = cierra
            ? original.Igv - previo.Igv
            : Montos.Redondear(valorVenta * Montos.TasaIgv);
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
        };
    }

    internal static ComprobanteLinea Crear(int orden, Producto producto, decimal cantidad)
    {
        if (cantidad <= 0)
            throw new DomainException($"La cantidad de {producto.Codigo} debe ser mayor que cero.");

        var valorVenta = Montos.Redondear(cantidad * producto.ValorUnitario);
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
            Igv = Montos.Redondear(valorVenta * Montos.TasaIgv),
        };
    }
}

/// <summary>Lo ya acreditado de una línea con notas de crédito anteriores.</summary>
public readonly record struct Acreditado(decimal Cantidad, decimal ValorVenta, decimal Igv)
{
    public static Acreditado Sumar(IEnumerable<ComprobanteLinea> lineas)
    {
        var lista = lineas.ToList();
        return new(lista.Sum(l => l.Cantidad), lista.Sum(l => l.ValorVenta), lista.Sum(l => l.Igv));
    }
}

/// <summary>
/// Factura, boleta o nota de crédito. Guarda una copia de los datos del cliente y de los productos
/// tal como estaban al emitir: un comprobante emitido no cambia aunque luego
/// se edite el cliente o el precio del producto.
/// </summary>
public sealed class Comprobante
{
    /// <summary>Desde este total, una boleta debe identificar al comprador.</summary>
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
    public decimal TotalIgv { get; private set; }
    public decimal Total { get; private set; }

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

    // Solo en notas de crédito: el comprobante que modifican y por qué.
    public int? ReferenciaId { get; private set; }
    public TipoComprobante? ReferenciaTipo { get; private set; }
    public string? ReferenciaNumero { get; private set; }
    public DateOnly? ReferenciaFecha { get; private set; }
    public MotivoNotaCredito? MotivoNota { get; private set; }
    /// <summary>Explicación del motivo, con palabras del emisor. Va en el XML y en el PDF.</summary>
    public string? SustentoNota { get; private set; }

    public const int LargoMaximoSustento = 250;

    /// <summary>Tras estos intentos fallidos el envío automático se detiene y el comprobante pasa a Error.</summary>
    public const int MaximoIntentos = 10;

    private readonly List<ComprobanteLinea> _lineas = [];
    public IReadOnlyList<ComprobanteLinea> Lineas => _lineas;

    /// <summary>Número completo, por ejemplo F001-123.</summary>
    public string Numero => $"{Serie}-{Correlativo}";

    private Comprobante() { }

    public static Comprobante Emitir(
        Serie serie,
        Cliente cliente,
        DateOnly fechaEmision,
        IReadOnlyCollection<(Producto Producto, decimal Cantidad)> items)
    {
        if (items.Count == 0)
            throw new DomainException("El comprobante debe tener al menos un producto.");
        if (serie.Tipo == TipoComprobante.NotaCredito)
            throw new DomainException("Una nota de crédito se emite desde el comprobante que modifica.");

        if (serie.Tipo == TipoComprobante.Factura && cliente.TipoDocumento != TipoDocumentoIdentidad.Ruc)
            throw new DomainException("Una factura solo puede emitirse a un cliente con RUC.");

        var comprobante = new Comprobante
        {
            Tipo = serie.Tipo,
            Serie = serie.Codigo,
            FechaEmision = fechaEmision,
            ClienteTipoDocumento = cliente.TipoDocumento,
            ClienteNumeroDocumento = cliente.NumeroDocumento,
            ClienteRazonSocial = cliente.RazonSocial,
            ClienteDireccion = cliente.Direccion,
        };

        var orden = 1;
        foreach (var (producto, cantidad) in items)
            comprobante._lineas.Add(ComprobanteLinea.Crear(orden++, producto, cantidad));

        comprobante.SumarTotales();

        if (serie.Tipo == TipoComprobante.Boleta
            && cliente.TipoDocumento == TipoDocumentoIdentidad.SinDocumento
            && comprobante.Total > LimiteBoletaSinDocumento)
            throw new DomainException(
                $"Una boleta mayor a S/ {LimiteBoletaSinDocumento:0} debe identificar al comprador con DNI o RUC.");

        // El correlativo se toma al final, para no consumir números si algo falla.
        comprobante.Correlativo = serie.SiguienteCorrelativo();
        return comprobante;
    }

    /// <summary>
    /// Emite una nota de crédito sobre un comprobante aceptado por SUNAT.
    /// Los motivos de anulación o devolución total acreditan todo el comprobante y solo caben si no hubo
    /// notas antes; la devolución por ítem acredita cantidades hasta lo que falta devolver de cada línea.
    /// </summary>
    /// <param name="notasPrevias">Notas de crédito ya emitidas sobre el original (las rechazadas no cuentan).</param>
    /// <param name="items">Solo para devolución por ítem: número de línea del original y cantidad a devolver.</param>
    public static Comprobante EmitirNotaCredito(
        Serie serie,
        Comprobante original,
        IReadOnlyCollection<Comprobante> notasPrevias,
        MotivoNotaCredito motivo,
        string sustento,
        DateOnly fechaEmision,
        IReadOnlyCollection<(int Orden, decimal Cantidad)> items)
    {
        if (original.Tipo is not (TipoComprobante.Factura or TipoComprobante.Boleta))
            throw new DomainException("Una nota de crédito solo modifica facturas o boletas.");
        if (serie.Tipo != TipoComprobante.NotaCredito)
            throw new DomainException($"La serie {serie.Codigo} no es de notas de crédito.");
        // SUNAT exige que la serie de la nota empiece con la misma letra que la del comprobante: F con F, B con B.
        if (serie.Codigo[0] != original.Serie[0])
            throw new DomainException(
                $"La nota de {original.Numero} debe ir en una serie que empiece con {original.Serie[0]}, no en {serie.Codigo}.");
        if (original.Estado != EstadoSunat.Aceptado)
            throw new DomainException(
                $"Solo se emite una nota de crédito sobre un comprobante aceptado por SUNAT; {original.Numero} está {original.Estado}.");
        if (!Enum.IsDefined(motivo))
            throw new DomainException("El motivo de la nota de crédito no es válido.");
        if (motivo == MotivoNotaCredito.AnulacionErrorRuc && original.Tipo != TipoComprobante.Factura)
            throw new DomainException("La anulación por error en el RUC solo aplica a facturas.");
        sustento = sustento?.Trim() ?? "";
        if (sustento.Length == 0)
            throw new DomainException("Explica el motivo de la nota de crédito.");
        if (sustento.Length > LargoMaximoSustento)
            throw new DomainException($"El sustento admite hasta {LargoMaximoSustento} caracteres.");
        if (fechaEmision < original.FechaEmision)
            throw new DomainException("La nota no puede tener fecha anterior al comprobante que modifica.");

        var vigentes = notasPrevias.Where(n => n.Estado != EstadoSunat.Rechazado && n.ReferenciaId == original.Id).ToList();
        var acreditado = vigentes.SelectMany(n => n.Lineas)
            .GroupBy(l => l.OrdenOriginal ?? 0)
            .ToDictionary(g => g.Key, g => Acreditado.Sumar(g));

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
            MotivoNota = motivo,
            SustentoNota = sustento,
        };

        if (motivo.EsTotal())
        {
            if (vigentes.Count > 0)
                throw new DomainException(
                    $"{original.Numero} ya tiene notas de crédito ({string.Join(", ", vigentes.Select(n => n.Numero))}). "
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
                nota._lineas.Add(ComprobanteLinea.Acreditar(orden++, linea, cantidad, previo));
            }
        }

        nota.SumarTotales();
        nota.Correlativo = serie.SiguienteCorrelativo();
        return nota;
    }

    /// <summary>Los totales se suman desde las líneas ya redondeadas, como valida SUNAT.</summary>
    private void SumarTotales()
    {
        TotalGravado = _lineas.Sum(l => l.ValorVenta);
        TotalIgv = _lineas.Sum(l => l.Igv);
        Total = TotalGravado + TotalIgv;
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
