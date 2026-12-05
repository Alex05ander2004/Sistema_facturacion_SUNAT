using System.Globalization;

namespace Facturacion.Domain;

public enum EstadoBaja
{
    /// <summary>Firmada, aún no enviada o esperando un reintento.</summary>
    Pendiente,
    /// <summary>SUNAT la recibió y dio un ticket; se consulta hasta que termine de procesarla.</summary>
    EnProceso,
    /// <summary>SUNAT la aceptó: el comprobante quedó dado de baja.</summary>
    Aceptada,
    /// <summary>SUNAT la rechazó: el comprobante sigue vigente.</summary>
    Rechazada,
    /// <summary>No se pudo completar (error del envío o sin respuesta tras varios intentos). El comprobante sigue vigente.</summary>
    Error,
}

/// <summary>
/// Comunicación de baja (RA): avisa a SUNAT que una factura, o una nota de una factura, ya aceptada
/// queda sin efecto. Se envía con sendSummary, que no responde al momento: devuelve un ticket que se
/// consulta con getStatus hasta obtener el CDR. Cada comunicación da de baja un solo comprobante.
/// </summary>
public sealed class ComunicacionBaja
{
    /// <summary>Días calendario, contados desde la emisión, en que se puede dar de baja un comprobante.</summary>
    public const int PlazoDias = 7;
    public const int LargoMaximoMotivo = 100;
    /// <summary>Tras estos intentos sin respuesta útil (en cada etapa) la comunicación pasa a Error.</summary>
    public const int MaximoIntentos = 10;

    public int Id { get; private set; }
    /// <summary>Fecha de generación (IssueDate). Junto con el correlativo forma el identificador RA-AAAAMMDD-N.</summary>
    public DateOnly Fecha { get; private set; }
    /// <summary>Correlativo del día: la primera comunicación de cada fecha es la 1.</summary>
    public int Correlativo { get; private set; }

    public int ComprobanteId { get; private set; }
    public TipoComprobante ComprobanteTipo { get; private set; }
    public string ComprobanteSerie { get; private set; } = "";
    public int ComprobanteCorrelativo { get; private set; }
    /// <summary>Fecha de emisión del comprobante (ReferenceDate).</summary>
    public DateOnly ComprobanteFecha { get; private set; }
    public string Motivo { get; private set; } = "";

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

    public string Identificador => $"RA-{Fecha.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{Correlativo}";
    public string ComprobanteNumero => $"{ComprobanteSerie}-{ComprobanteCorrelativo}";
    public bool EnCurso => Estado is EstadoBaja.Pendiente or EstadoBaja.EnProceso;

    private ComunicacionBaja() { }

    /// <summary>Último día en que el comprobante puede darse de baja, o null si no se da de baja con una RA.</summary>
    public static DateOnly? FechaLimite(Comprobante c) =>
        SeDaDeBajaConRa(c) ? c.FechaEmision.AddDays(PlazoDias) : null;

    /// <summary>Facturas y sus notas (serie F). Las boletas y sus notas van en el resumen diario.</summary>
    private static bool SeDaDeBajaConRa(Comprobante c) =>
        c.Tipo == TipoComprobante.Factura
        || ((c.Tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito) && c.Serie[0] == 'F');

    /// <param name="notas">Notas emitidas sobre el comprobante (vacío si el comprobante es una nota).</param>
    /// <param name="correlativo">Siguiente correlativo de comunicaciones de baja del día.</param>
    public static ComunicacionBaja Crear(
        Comprobante comprobante, IReadOnlyCollection<Comprobante> notas, string motivo, DateOnly hoy, int correlativo)
    {
        if (!SeDaDeBajaConRa(comprobante))
            throw new DomainException(
                "Las boletas y sus notas se dan de baja en el resumen diario, que el sistema todavía no envía. "
                + "Para anular una boleta, emite una nota de crédito.");
        switch (comprobante.Estado)
        {
            case EstadoSunat.Anulado:
                throw new DomainException($"{comprobante.Numero} ya fue dado de baja.");
            case EstadoSunat.Rechazado:
                throw new DomainException($"{comprobante.Numero} fue rechazado por SUNAT: no tiene validez y no necesita baja.");
            case not EstadoSunat.Aceptado:
                throw new DomainException(
                    $"Solo se da de baja un comprobante aceptado por SUNAT; {comprobante.Numero} está {comprobante.Estado}.");
        }
        if (comprobante.BajaEnCurso)
            throw new DomainException($"{comprobante.Numero} ya tiene una comunicación de baja en curso.");

        var limite = comprobante.FechaEmision.AddDays(PlazoDias);
        if (hoy > limite)
            throw new DomainException(
                $"El plazo para dar de baja {comprobante.Numero} venció el {limite:dd/MM/yyyy} "
                + $"({PlazoDias} días calendario desde su emisión). Anúlalo con una nota de crédito.");

        var vigentes = notas.Where(n => n.ReferenciaId == comprobante.Id && n.EstaVigente).Select(n => n.Numero).ToList();
        if (vigentes.Count > 0)
            throw new DomainException(
                $"{comprobante.Numero} tiene notas vigentes ({string.Join(", ", vigentes)}). Da de baja primero esas notas.");

        motivo = motivo?.Trim() ?? "";
        if (motivo.Length == 0)
            throw new DomainException("Explica por qué se da de baja el comprobante.");
        if (motivo.Length > LargoMaximoMotivo)
            throw new DomainException($"El motivo admite hasta {LargoMaximoMotivo} caracteres.");
        if (correlativo is < 1 or > 99999)
            throw new DomainException("Se alcanzó el máximo de comunicaciones de baja del día.");

        comprobante.IniciarBaja();
        return new ComunicacionBaja
        {
            Fecha = hoy,
            Correlativo = correlativo,
            ComprobanteId = comprobante.Id,
            ComprobanteTipo = comprobante.Tipo,
            ComprobanteSerie = comprobante.Serie,
            ComprobanteCorrelativo = comprobante.Correlativo,
            ComprobanteFecha = comprobante.FechaEmision,
            Motivo = motivo,
        };
    }

    public void RegistrarFirma(string xmlFirmado) => XmlFirmado = xmlFirmado;

    /// <summary>Nombre de archivo que exige SUNAT: RUC-RA-AAAAMMDD-N.</summary>
    public string NombreArchivo(string rucEmisor) => $"{rucEmisor}-{Identificador}";

    /// <summary>
    /// Registra la respuesta de sendSummary: un ticket (SUNAT la recibió) o la falla.
    /// </summary>
    public void RegistrarEnvio(string? ticket, ResultadoEnvio? falla, Comprobante comprobante, DateTimeOffset ahora)
    {
        if (Estado != EstadoBaja.Pendiente)
            throw new DomainException($"La comunicación {Identificador} ya fue enviada a SUNAT.");
        Verificar(comprobante);
        FechaRespuesta = ahora;

        if (!string.IsNullOrWhiteSpace(ticket))
        {
            Ticket = ticket.Trim();
            Estado = EstadoBaja.EnProceso;
            CodigoRespuesta = null;
            DescripcionRespuesta = $"SUNAT recibió la comunicación con el ticket {Ticket} y la está procesando.";
            // Cada etapa tiene sus propios intentos: ahora empiezan las consultas del ticket.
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
                Terminar(EstadoBaja.Rechazada, comprobante);
                break;
            case TipoResultadoEnvio.FalloTemporal:
                DescripcionRespuesta = Recortar($"Sin respuesta de SUNAT tras {Intentos} intentos. Último error: {resultado.Descripcion}");
                Terminar(EstadoBaja.Error, comprobante);
                break;
            default:
                Terminar(EstadoBaja.Error, comprobante);
                break;
        }
    }

    /// <summary>
    /// Registra la respuesta de getStatus: el CDR (aceptada o rechazada), un error, o que SUNAT sigue procesando.
    /// </summary>
    public void RegistrarEstado(ResultadoEnvio resultado, Comprobante comprobante, DateTimeOffset ahora)
    {
        if (Estado != EstadoBaja.EnProceso)
            throw new DomainException($"La comunicación {Identificador} no está esperando respuesta de SUNAT.");
        Verificar(comprobante);
        // El CDR debe ser de esta comunicación: nunca se guarda la constancia de otra.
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
                comprobante.ConfirmarBaja();
                break;
            case TipoResultadoEnvio.Rechazado:
                Responder(resultado);
                Cdr = resultado.Cdr;
                Terminar(EstadoBaja.Rechazada, comprobante);
                break;
            case TipoResultadoEnvio.FalloTemporal when Intentos < MaximoIntentos:
                // SUNAT sigue procesando (98) o no respondió: se vuelve a preguntar. La descripción del ticket se conserva.
                CodigoRespuesta = resultado.Codigo;
                Reintentar(ahora);
                break;
            case TipoResultadoEnvio.FalloTemporal:
                CodigoRespuesta = resultado.Codigo;
                DescripcionRespuesta = Recortar(
                    $"SUNAT no terminó de procesar el ticket {Ticket} tras {Intentos} consultas. Último mensaje: {resultado.Descripcion}. "
                    + "Verifica en SUNAT Operaciones en Línea si el comprobante quedó de baja antes de volver a intentarlo.");
                Terminar(EstadoBaja.Error, comprobante);
                break;
            default:
                Responder(resultado);
                Terminar(EstadoBaja.Error, comprobante);
                break;
        }
    }

    private void Verificar(Comprobante comprobante)
    {
        if (comprobante.Id != ComprobanteId)
            throw new ArgumentException("El comprobante no es el de esta comunicación de baja.", nameof(comprobante));
    }

    private void Responder(ResultadoEnvio r)
    {
        CodigoRespuesta = r.Codigo;
        DescripcionRespuesta = Recortar(r.Descripcion);
    }

    private void Reintentar(DateTimeOffset ahora) =>
        // Espera creciente: 1, 2, 4, 8... minutos, como máximo una hora.
        ProximoIntento = ahora.AddMinutes(Math.Min(Math.Pow(2, Intentos - 1), 60));

    private void Terminar(EstadoBaja estado, Comprobante comprobante)
    {
        Estado = estado;
        ProximoIntento = null;
        comprobante.RevertirBaja();
    }

    private static string Recortar(string texto) => texto.Length <= 1000 ? texto : texto[..1000];
}
