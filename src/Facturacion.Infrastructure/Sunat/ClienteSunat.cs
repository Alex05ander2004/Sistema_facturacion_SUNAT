using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Facturacion.Infrastructure.Sunat;

public sealed class OpcionesSunat
{
    /// <summary>Servicio beta de SUNAT: acepta cualquier comprobante de prueba y no tiene valor tributario.</summary>
    public const string UrlBeta = "https://e-beta.sunat.gob.pe/ol-ti-itcpfegem-beta/billService";

    /// <summary>Consulta de CDR en producción. SUNAT no ofrece este servicio en el ambiente beta.</summary>
    public const string UrlConsultaProduccion = "https://e-factura.sunat.gob.pe/ol-it-wsconscpegem/billConsultService";

    public string Url { get; set; } = UrlBeta;
    public string UrlConsulta { get; set; } = UrlConsultaProduccion;
    /// <summary>RUC seguido del usuario SOL, por ejemplo 20000000001MODDATOS.</summary>
    public string Usuario { get; set; } = "";
    public string Clave { get; set; } = "";
    public int TimeoutSegundos { get; set; } = 30;
    /// <summary>Si es true, un proceso en segundo plano envía los comprobantes pendientes.</summary>
    public bool EnvioAutomatico { get; set; } = true;
    public int IntervaloSegundos { get; set; } = 30;
}

/// <summary>
/// Cliente del servicio SOAP billService de SUNAT (operación sendBill).
/// El XML viaja dentro de un ZIP en base64 y la respuesta es otro ZIP con el CDR.
/// </summary>
public sealed partial class ClienteSunat(HttpClient http, IOptions<OpcionesSunat> opciones, ILogger<ClienteSunat> logger)
    : IClienteSunat
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Ser = "http://service.sunat.gob.pe";
    private static readonly XNamespace Wsse =
        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    public async Task<ResultadoEnvio> EnviarAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default)
    {
        var o = opciones.Value;
        var zip = Comprimir(nombreArchivo, xmlFirmado);
        var operacion = new XElement(Ser + "sendBill",
            new XElement("fileName", $"{nombreArchivo}.zip"),
            new XElement("contentFile", Convert.ToBase64String(zip)));

        using var solicitud = Solicitud(o.Url, "urn:sendBill", operacion);
        try
        {
            using var respuesta = await http.SendAsync(solicitud, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            var resultado = Interpretar(cuerpo)
                ?? ResultadoEnvio.SinRespuesta($"SUNAT respondió HTTP {(int)respuesta.StatusCode} sin un mensaje reconocible.");
            logger.LogInformation("Envío de {Archivo} a SUNAT: {Tipo} {Codigo} {Descripcion}",
                nombreArchivo, resultado.Tipo, resultado.Codigo, resultado.Descripcion);
            return resultado;
        }
        catch (Exception ex) when (ex is HttpRequestException or XmlException or InvalidDataException or FormatException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "No se pudo enviar {Archivo} a SUNAT", nombreArchivo);
            return ResultadoEnvio.SinRespuesta(ex is TaskCanceledException
                ? $"SUNAT no respondió en {o.TimeoutSegundos} segundos."
                : ex.Message);
        }
    }

    public async Task<ResultadoConsulta> ConsultarCdrAsync(
        string ruc, TipoComprobante tipo, string serie, int correlativo, CancellationToken ct = default)
    {
        var o = opciones.Value;
        var operacion = new XElement(Ser + "getStatusCdr",
            new XElement("rucComprobante", ruc),
            new XElement("tipoComprobante", tipo.Codigo()),
            new XElement("serieComprobante", serie),
            new XElement("numeroComprobante", correlativo));

        using var solicitud = Solicitud(o.UrlConsulta, "urn:getStatusCdr", operacion);
        try
        {
            using var respuesta = await http.SendAsync(solicitud, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            // Con credenciales que no son de producción SUNAT responde 401 con texto plano, no un Fault.
            var resultado = respuesta.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? new ResultadoConsulta(null, ErrorCredencialesConsulta, null)
                : InterpretarConsulta(cuerpo)
                  ?? new ResultadoConsulta(null, $"SUNAT respondió HTTP {(int)respuesta.StatusCode} sin un mensaje reconocible.", null);
            logger.LogInformation("Consulta de CDR {Serie}-{Correlativo}: {Codigo} {Mensaje} (CDR: {TieneCdr})",
                serie, correlativo, resultado.Codigo, resultado.Mensaje, resultado.Cdr is not null);
            return resultado;
        }
        catch (Exception ex) when (ex is HttpRequestException or XmlException or InvalidDataException or FormatException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "No se pudo consultar el CDR de {Serie}-{Correlativo}", serie, correlativo);
            return new ResultadoConsulta(null, ex is TaskCanceledException
                ? $"SUNAT no respondió en {o.TimeoutSegundos} segundos."
                : ex.Message, null);
        }
    }

    public async Task<ResultadoResumen> EnviarResumenAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default)
    {
        var o = opciones.Value;
        var operacion = new XElement(Ser + "sendSummary",
            new XElement("fileName", $"{nombreArchivo}.zip"),
            new XElement("contentFile", Convert.ToBase64String(Comprimir(nombreArchivo, xmlFirmado))));

        using var solicitud = Solicitud(o.Url, "urn:sendSummary", operacion);
        try
        {
            using var respuesta = await http.SendAsync(solicitud, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            var resultado = InterpretarResumen(cuerpo)
                ?? new ResultadoResumen(null, ResultadoEnvio.SinRespuesta(
                    $"SUNAT respondió HTTP {(int)respuesta.StatusCode} sin un mensaje reconocible."));
            logger.LogInformation("Envío de {Archivo} a SUNAT: ticket {Ticket} {Codigo} {Descripcion}",
                nombreArchivo, resultado.Ticket, resultado.Falla?.Codigo, resultado.Falla?.Descripcion);
            return resultado;
        }
        catch (Exception ex) when (ex is HttpRequestException or XmlException or FormatException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "No se pudo enviar {Archivo} a SUNAT", nombreArchivo);
            return new ResultadoResumen(null, ResultadoEnvio.SinRespuesta(ex is TaskCanceledException
                ? $"SUNAT no respondió en {o.TimeoutSegundos} segundos."
                : ex.Message));
        }
    }

    public async Task<ResultadoEnvio> ConsultarTicketAsync(string ticket, CancellationToken ct = default)
    {
        var o = opciones.Value;
        using var solicitud = Solicitud(o.Url, "urn:getStatus", new XElement(Ser + "getStatus", new XElement("ticket", ticket)));
        try
        {
            using var respuesta = await http.SendAsync(solicitud, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            var resultado = InterpretarTicket(cuerpo)
                ?? ResultadoEnvio.SinRespuesta($"SUNAT respondió HTTP {(int)respuesta.StatusCode} sin un mensaje reconocible.");
            logger.LogInformation("Consulta del ticket {Ticket}: {Tipo} {Codigo} {Descripcion}",
                ticket, resultado.Tipo, resultado.Codigo, resultado.Descripcion);
            return resultado;
        }
        catch (Exception ex) when (ex is HttpRequestException or XmlException or InvalidDataException or FormatException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "No se pudo consultar el ticket {Ticket}", ticket);
            return ResultadoEnvio.SinRespuesta(ex is TaskCanceledException
                ? $"SUNAT no respondió en {o.TimeoutSegundos} segundos."
                : ex.Message);
        }
    }

    /// <summary>
    /// Si el cuerpo es un sobre SOAP. Cuando el servicio beta se satura responde HTTP 401 con una página
    /// HTML que ni siquiera es XML válido: se trata como "sin respuesta" (se reintenta), no como error de lectura.
    /// </summary>
    private static bool EsSobreSoap(string cuerpo) =>
        !string.IsNullOrWhiteSpace(cuerpo) && cuerpo.TrimStart().StartsWith('<')
        && cuerpo.Contains("Envelope", StringComparison.Ordinal);

    /// <summary>Código con que getStatus indica que SUNAT todavía procesa el ticket.</summary>
    public const string TicketEnProceso = "98";

    /// <summary>Respuesta de sendSummary: el ticket, o un Fault con el código de error. Null si no es ninguno.</summary>
    public static ResultadoResumen? InterpretarResumen(string cuerpoSoap)
    {
        if (!EsSobreSoap(cuerpoSoap)) return null;
        var doc = XDocument.Parse(cuerpoSoap);
        var ticket = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ticket")?.Value.Trim();
        if (!string.IsNullOrEmpty(ticket)) return new ResultadoResumen(ticket, null);
        return Interpretar(cuerpoSoap) is { } falla ? new ResultadoResumen(null, falla) : null;
    }

    /// <summary>
    /// Respuesta de getStatus: status con statusCode (0 procesado, 98 en proceso, 99 procesado con errores)
    /// y, al terminar, el CDR en content. También acepta un Fault. Null si no es ninguno.
    /// </summary>
    public static ResultadoEnvio? InterpretarTicket(string cuerpoSoap)
    {
        if (!EsSobreSoap(cuerpoSoap)) return null;
        var doc = XDocument.Parse(cuerpoSoap);
        var estado = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "status");
        if (estado is not null)
        {
            string? Hijo(string nombre) => estado.Elements().FirstOrDefault(e => e.Name.LocalName == nombre)?.Value.Trim();
            var codigo = Hijo("statusCode");
            var contenido = Hijo("content");
            if (codigo == TicketEnProceso)
                return new ResultadoEnvio(TipoResultadoEnvio.FalloTemporal, codigo, "SUNAT aún procesa el ticket.", [], null);
            if (!string.IsNullOrEmpty(contenido))
                return LeerCdr(Convert.FromBase64String(contenido));
            return codigo == "99"
                ? ResultadoEnvio.DesdeFalla("99", "SUNAT procesó el ticket con errores y no devolvió la constancia.") with { Tipo = TipoResultadoEnvio.Error }
                : ResultadoEnvio.SinRespuesta($"SUNAT respondió el estado {codigo} sin constancia.");
        }

        if (Interpretar(cuerpoSoap) is not { } falla) return null;
        // 0127: el ticket no existe. Volver a preguntar no lo hará aparecer.
        return falla.Codigo == "0127" || falla.Codigo == "127" ? falla with { Tipo = TipoResultadoEnvio.Error } : falla;
    }

    public const string ErrorCredencialesConsulta =
        "SUNAT rechazó el usuario o la clave SOL. La consulta de CDR solo existe en producción y necesita credenciales SOL reales.";

    /// <summary>Sobre SOAP con las credenciales SOL (WS-Security UsernameToken) y la operación pedida.</summary>
    private HttpRequestMessage Solicitud(string url, string accion, XElement operacion)
    {
        var o = opciones.Value;
        var sobre = new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soapenv", Soap),
                new XAttribute(XNamespace.Xmlns + "ser", Ser),
                new XAttribute(XNamespace.Xmlns + "wsse", Wsse),
                new XElement(Soap + "Header",
                    new XElement(Wsse + "Security",
                        new XElement(Wsse + "UsernameToken",
                            new XElement(Wsse + "Username", o.Usuario),
                            new XElement(Wsse + "Password", o.Clave)))),
                new XElement(Soap + "Body", operacion)));

        var solicitud = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(sobre.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml"),
        };
        solicitud.Headers.Add("SOAPAction", accion);
        return solicitud;
    }

    /// <summary>
    /// Lee la respuesta de getStatusCdr: statusCdr con statusCode, statusMessage y, si existe, el CDR
    /// en content. También acepta un Fault (por ejemplo, credenciales incorrectas). Null si no es ninguno.
    /// </summary>
    public static ResultadoConsulta? InterpretarConsulta(string cuerpoSoap)
    {
        if (!EsSobreSoap(cuerpoSoap)) return null;
        var doc = XDocument.Parse(cuerpoSoap);
        string? Hijo(XElement padre, string nombre) =>
            padre.Elements().FirstOrDefault(e => e.Name.LocalName == nombre)?.Value.Trim();

        var estado = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "statusCdr");
        if (estado is not null)
        {
            var contenido = Hijo(estado, "content");
            var cdr = string.IsNullOrEmpty(contenido) ? null : LeerCdr(Convert.FromBase64String(contenido));
            return new ResultadoConsulta(Hijo(estado, "statusCode"), Hijo(estado, "statusMessage") ?? "", cdr);
        }

        // Un Fault se interpreta igual que en el envío; aquí solo interesan su código y mensaje.
        return Interpretar(cuerpoSoap) is { Cdr: null } falla ? new ResultadoConsulta(falla.Codigo, falla.Descripcion, null) : null;
    }

    /// <summary>ZIP con un único archivo RUC-TIPO-SERIE-NUMERO.xml, como exige SUNAT.</summary>
    public static byte[] Comprimir(string nombreArchivo, string xml)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entrada = zip.CreateEntry($"{nombreArchivo}.xml", CompressionLevel.Optimal).Open();
            var bytes = new UTF8Encoding(false).GetBytes(xml);
            entrada.Write(bytes);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Lee la respuesta SOAP: o trae el CDR (applicationResponse) o un Fault con el código de error.
    /// Devuelve null si no es ninguno de los dos.
    /// </summary>
    public static ResultadoEnvio? Interpretar(string cuerpoSoap)
    {
        if (!EsSobreSoap(cuerpoSoap)) return null;
        var doc = XDocument.Parse(cuerpoSoap);

        var cdrBase64 = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "applicationResponse")?.Value;
        if (!string.IsNullOrWhiteSpace(cdrBase64))
            return LeerCdr(Convert.FromBase64String(cdrBase64.Trim()));

        var falla = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault");
        if (falla is null) return null;

        var faultcode = falla.Elements().FirstOrDefault(e => e.Name.LocalName == "faultcode")?.Value ?? "";
        var faultstring = falla.Elements().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value.Trim() ?? "";

        // SUNAT pone el código al final de faultcode (soap-env:Client.1033) o, a veces, como faultstring.
        var codigo = CodigoAlFinal().Match(faultcode) is { Success: true } m ? m.Groups[1].Value
            : CodigoSolo().IsMatch(faultstring) ? faultstring
            : null;
        var descripcion = faultstring.Length > 0 && faultstring != codigo ? faultstring : $"Error {codigo ?? faultcode} de SUNAT";
        return ResultadoEnvio.DesdeFalla(codigo, descripcion);
    }

    /// <summary>Abre el ZIP del CDR y lee su ApplicationResponse: código, descripción y observaciones.</summary>
    public static ResultadoEnvio LeerCdr(byte[] cdrZip)
    {
        using var zip = new ZipArchive(new MemoryStream(cdrZip), ZipArchiveMode.Read);
        var entrada = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("El CDR de SUNAT no contiene un XML.");

        using var flujo = entrada.Open();
        var raiz = XDocument.Load(flujo).Root!;

        var respuesta = raiz.Descendants().First(e => e.Name.LocalName == "DocumentResponse")
            .Elements().First(e => e.Name.LocalName == "Response");
        string Valor(string nombre) =>
            respuesta.Elements().FirstOrDefault(e => e.Name.LocalName == nombre)?.Value.Trim() ?? "";

        var observaciones = raiz.Elements().Where(e => e.Name.LocalName == "Note")
            .Select(e => e.Value.Trim()).Where(n => n.Length > 0).ToList();

        return ResultadoEnvio.DesdeCdr(Valor("ResponseCode"), Valor("Description"), observaciones, cdrZip)
            with { Referencia = Valor("ReferenceID") is { Length: > 0 } r ? r : null };
    }

    [GeneratedRegex(@"(\d+)\s*$")]
    private static partial Regex CodigoAlFinal();

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex CodigoSolo();
}
