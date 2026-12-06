using System.Globalization;

namespace Facturacion.Domain;

/// <summary>Un comprobante informado en un resumen diario, en el orden de sus líneas (LineID).</summary>
public sealed class ResumenDiarioLinea
{
    public int Id { get; private set; }
    public int Orden { get; private set; }
    public int ComprobanteId { get; private set; }
    public TipoComprobante ComprobanteTipo { get; private set; }
    public string ComprobanteSerie { get; private set; } = "";
    public int ComprobanteCorrelativo { get; private set; }
    public string Moneda { get; private set; } = Monedas.Soles;
    public decimal Total { get; private set; }

    public string ComprobanteNumero => $"{ComprobanteSerie}-{ComprobanteCorrelativo}";

    private ResumenDiarioLinea() { }

    internal static ResumenDiarioLinea Crear(int orden, Comprobante c) => new()
    {
        Orden = orden,
        ComprobanteId = c.Id,
        ComprobanteTipo = c.Tipo,
        ComprobanteSerie = c.Serie,
        ComprobanteCorrelativo = c.Correlativo,
        Moneda = c.Moneda,
        Total = c.Total,
    };
}

/// <summary>
/// Resumen diario (RC, SummaryDocuments) que informa a SUNAT boletas y sus notas con estado 1, adicionar:
/// es la otra forma de enviarlas, en lugar de una por una con sendBill. Agrupa comprobantes de una misma
/// fecha de emisión. Comparte la numeración RC-AAAAMMDD-N con los resúmenes que dan de baja boletas.
/// Como la baja, se envía con sendSummary y se resuelve consultando el ticket.
/// </summary>
public sealed class ResumenDiario
{
    /// <summary>Líneas que SUNAT admite en un resumen.</summary>
    public const int MaximoLineas = 500;
    /// <summary>Días calendario, contados desde la emisión, para informar una boleta en un resumen.</summary>
    public const int PlazoDias = 7;
    public const int MaximoIntentos = 10;

    public int Id { get; private set; }
    /// <summary>Fecha de generación (IssueDate).</summary>
    public DateOnly Fecha { get; private set; }
    public int Correlativo { get; private set; }
    /// <summary>Fecha de emisión de los comprobantes que informa (ReferenceDate).</summary>
    public DateOnly FechaEmision { get; private set; }

    public EstadoBaja Estado { get; private set; } = EstadoBaja.Pendiente;
    public string? XmlFirmado { get; private set; }
    public string? Ticket { get; private set; }
    public string? CodigoRespuesta { get; private set; }
    public string? DescripcionRespuesta { get; private set; }
    public string? Observaciones { get; private set; }
    public byte[]? Cdr { get; private set; }
    public int Intentos { get; private set; }
    public DateTimeOffset? ProximoIntento { get; private set; }
    public DateTimeOffset? FechaRespuesta { get; private set; }

    private readonly List<ResumenDiarioLinea> _lineas = [];
    public IReadOnlyList<ResumenDiarioLinea> Lineas => _lineas;

    public string Identificador => $"RC-{Fecha.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{Correlativo}";
    public bool EnCurso => Estado is EstadoBaja.Pendiente or EstadoBaja.EnProceso;

    private ResumenDiario() { }

    /// <summary>Último día para informar un comprobante emitido en esa fecha.</summary>
    public static DateOnly FechaLimite(DateOnly fechaEmision) => fechaEmision.AddDays(PlazoDias);

    /// <param name="comprobantes">Boletas o notas de boleta marcadas para el resumen, todas de la misma fecha de emisión.</param>
    /// <param name="correlativo">Siguiente correlativo RC del día (compartido con los resúmenes de baja).</param>
    public static ResumenDiario Crear(IReadOnlyList<Comprobante> comprobantes, DateOnly hoy, int correlativo)
    {
        if (comprobantes.Count == 0)
            throw new DomainException("No hay boletas por informar en el resumen diario.");
        if (comprobantes.Count > MaximoLineas)
            throw new DomainException($"Un resumen diario lleva hasta {MaximoLineas} comprobantes.");
        var fechas = comprobantes.Select(c => c.FechaEmision).Distinct().ToList();
        if (fechas.Count > 1)
            throw new DomainException("Un resumen diario solo informa comprobantes emitidos el mismo día.");
        if (fechas[0] > hoy)
            throw new DomainException("No se informan comprobantes con fecha futura.");
        if (correlativo is < 1 or > 99999)
            throw new DomainException("Se alcanzó el máximo de resúmenes diarios del día.");
        if (comprobantes.Select(c => c.Id).Distinct().Count() != comprobantes.Count)
            throw new ArgumentException("Un comprobante no puede ir dos veces en el resumen.", nameof(comprobantes));

        var resumen = new ResumenDiario { Fecha = hoy, Correlativo = correlativo, FechaEmision = fechas[0] };
        var orden = 1;
        foreach (var c in comprobantes.OrderBy(c => c.Tipo == TipoComprobante.Boleta ? 0 : 1).ThenBy(c => c.Id))
        {
            c.IncluirEnResumen(resumen.Identificador);
            resumen._lineas.Add(ResumenDiarioLinea.Crear(orden++, c));
        }
        return resumen;
    }

    public void RegistrarFirma(string xmlFirmado) => XmlFirmado = xmlFirmado;

    /// <summary>Nombre de archivo que exige SUNAT: RUC-RC-AAAAMMDD-N.</summary>
    public string NombreArchivo(string rucEmisor) => $"{rucEmisor}-{Identificador}";

    /// <summary>Respuesta de sendSummary: un ticket (SUNAT lo recibió) o la falla.</summary>
    public void RegistrarEnvio(string? ticket, ResultadoEnvio? falla, IReadOnlyCollection<Comprobante> comprobantes, DateTimeOffset ahora)
    {
        if (Estado != EstadoBaja.Pendiente)
            throw new DomainException($"El resumen {Identificador} ya fue enviado a SUNAT.");
        Verificar(comprobantes);
        FechaRespuesta = ahora;

        if (!string.IsNullOrWhiteSpace(ticket))
        {
            Ticket = ticket.Trim();
            Estado = EstadoBaja.EnProceso;
            CodigoRespuesta = null;
            DescripcionRespuesta = $"SUNAT recibió el resumen con el ticket {Ticket} y lo está procesando.";
            Intentos = 0;
            ProximoIntento = ahora;
            return;
        }

        var resultado = falla ?? ResultadoEnvio.SinRespuesta("SUNAT no devolvió un ticket.");
        Intentos++;
        Responder(resultado);
        switch (resultado.Tipo)
        {
            case TipoResultadoEnvio.FalloTemporal when Intentos < MaximoIntentos:
                Reintentar(ahora);
                break;
            case TipoResultadoEnvio.Rechazado:
                Terminar(EstadoBaja.Rechazada, comprobantes, ahora);
                break;
            case TipoResultadoEnvio.FalloTemporal:
                DescripcionRespuesta = Recortar($"Sin respuesta de SUNAT tras {Intentos} intentos. Último error: {resultado.Descripcion}");
                Terminar(EstadoBaja.Error, comprobantes, ahora);
                break;
            default:
                Terminar(EstadoBaja.Error, comprobantes, ahora);
                break;
        }
    }

    /// <summary>Respuesta de getStatus: el CDR (aceptado o rechazado), un error, o que SUNAT sigue procesando.</summary>
    public void RegistrarEstado(ResultadoEnvio resultado, IReadOnlyCollection<Comprobante> comprobantes, DateTimeOffset ahora)
    {
        if (Estado != EstadoBaja.EnProceso)
            throw new DomainException($"El resumen {Identificador} no está esperando respuesta de SUNAT.");
        Verificar(comprobantes);
        if (resultado.Cdr is not null && resultado.Referencia is not null && resultado.Referencia != Identificador)
            throw new DomainException($"SUNAT devolvió el CDR de {resultado.Referencia}, no el de {Identificador}. No se registró.");

        Intentos++;
        FechaRespuesta = ahora;
        switch (resultado.Tipo)
        {
            case TipoResultadoEnvio.Aceptado when resultado.Cdr is not null:
                Responder(resultado);
                Observaciones = resultado.Observaciones.Count == 0 ? null : string.Join('\n', resultado.Observaciones);
                Cdr = resultado.Cdr;
                ProximoIntento = null;
                Estado = EstadoBaja.Aceptada;
                foreach (var c in comprobantes)
                    c.ConfirmarResumen(Identificador, resultado, ahora);
                break;
            case TipoResultadoEnvio.Rechazado:
                Responder(resultado);
                Cdr = resultado.Cdr;
                Terminar(EstadoBaja.Rechazada, comprobantes, ahora);
                break;
            case TipoResultadoEnvio.FalloTemporal when Intentos < MaximoIntentos:
                CodigoRespuesta = resultado.Codigo;
                Reintentar(ahora);
                break;
            case TipoResultadoEnvio.FalloTemporal:
                CodigoRespuesta = resultado.Codigo;
                DescripcionRespuesta = Recortar(
                    $"SUNAT no terminó de procesar el ticket {Ticket} tras {Intentos} consultas. Último mensaje: {resultado.Descripcion}. "
                    + "Verifica en SUNAT si las boletas quedaron informadas antes de volver a enviarlas.");
                Terminar(EstadoBaja.Error, comprobantes, ahora);
                break;
            default:
                Responder(resultado);
                Terminar(EstadoBaja.Error, comprobantes, ahora);
                break;
        }
    }

    private void Verificar(IReadOnlyCollection<Comprobante> comprobantes)
    {
        var ids = comprobantes.Select(c => c.Id).Order().ToList();
        if (!ids.SequenceEqual(_lineas.Select(l => l.ComprobanteId).Order()))
            throw new ArgumentException("Los comprobantes no son los de este resumen.", nameof(comprobantes));
    }

    private void Responder(ResultadoEnvio r)
    {
        CodigoRespuesta = r.Codigo;
        DescripcionRespuesta = Recortar(r.Descripcion);
    }

    private void Reintentar(DateTimeOffset ahora) =>
        ProximoIntento = ahora.AddMinutes(Math.Min(Math.Pow(2, Intentos - 1), 60));

    private void Terminar(EstadoBaja estado, IReadOnlyCollection<Comprobante> comprobantes, DateTimeOffset ahora)
    {
        Estado = estado;
        ProximoIntento = null;
        foreach (var c in comprobantes)
            c.FallarResumen(Identificador, CodigoRespuesta, DescripcionRespuesta ?? "sin detalle", ahora);
    }

    private static string Recortar(string texto) => texto.Length <= 1000 ? texto : texto[..1000];
}
