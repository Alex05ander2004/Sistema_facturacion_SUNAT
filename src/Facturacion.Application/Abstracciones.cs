using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

public interface IFacturacionDbContext
{
    DbSet<Emisor> Emisores { get; }
    DbSet<Cliente> Clientes { get; }
    DbSet<Producto> Productos { get; }
    DbSet<Serie> Series { get; }
    DbSet<Comprobante> Comprobantes { get; }
    DbSet<Usuario> Usuarios { get; }
    DbSet<ComunicacionBaja> Bajas { get; }
    DbSet<ResumenDiario> Resumenes { get; }
    DbSet<TipoCambio> TiposCambio { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Ejecuta la operación en una transacción, con la serie bloqueada para escritura.
    /// Otras emisiones de la misma serie esperan a que esta termine, así nunca
    /// obtienen el mismo correlativo.
    /// </summary>
    Task<T> ConSerieBloqueadaAsync<T>(string codigoSerie, Func<Serie, Task<T>> operacion, CancellationToken ct = default);

    /// <summary>
    /// Ejecuta la operación en una transacción, con el comprobante bloqueado para escritura.
    /// Así un envío manual y el envío automático nunca mandan el mismo comprobante a la vez.
    /// </summary>
    Task<T> ConComprobanteBloqueadoAsync<T>(int id, Func<Comprobante, Task<T>> operacion, CancellationToken ct = default);

    /// <summary>Bloquea la fila del comprobante hasta el fin de la transacción en curso.</summary>
    Task BloquearComprobanteAsync(int id, CancellationToken ct = default);

    /// <summary>
    /// Bloquea, hasta el fin de la transacción en curso, la numeración de las bajas de esa fecha y ese medio
    /// (RA o RC): dos bajas simultáneas nunca toman el mismo correlativo.
    /// </summary>
    Task BloquearBajasDelDiaAsync(DateOnly fecha, MedioBaja medio, CancellationToken ct = default);

    /// <summary>Ejecuta la operación en una transacción (para bloquear varias filas dentro de ella).</summary>
    Task<T> EnTransaccionAsync<T>(Func<Task<T>> operacion, CancellationToken ct = default);

    /// <summary>Bloquea la fila del resumen diario hasta el fin de la transacción en curso.</summary>
    Task BloquearResumenAsync(int id, CancellationToken ct = default);
}

/// <summary>Genera el XML UBL 2.1 del comprobante, todavía sin firmar.</summary>
public interface IGeneradorXml
{
    string Generar(Comprobante comprobante, Emisor emisor);
}

public sealed record XmlFirmado(string Xml, string Hash);

/// <summary>Firma el XML con el certificado digital del emisor.</summary>
public interface IFirmadorXml
{
    XmlFirmado Firmar(string xml);
}

/// <summary>
/// Genera el XML de una baja, todavía sin firmar: VoidedDocuments (RA) para facturas y sus notas,
/// SummaryDocuments (RC) con estado 3 para boletas y sus notas.
/// </summary>
public interface IGeneradorXmlBaja
{
    string Generar(ComunicacionBaja baja, Comprobante comprobante, Emisor emisor);

    /// <summary>Resumen diario (RC) que informa con estado 1 las boletas y notas de una fecha.</summary>
    string Generar(ResumenDiario resumen, IReadOnlyCollection<Comprobante> comprobantes, Emisor emisor);
}

/// <summary>Arma la representación impresa (PDF) del comprobante, con su código QR.</summary>
public interface IGeneradorPdf
{
    byte[] Generar(Comprobante comprobante, Emisor emisor);
}

/// <summary>Fecha de "hoy" en la zona horaria de Perú, inyectable para las pruebas.</summary>
public interface IReloj
{
    DateOnly Hoy { get; }

    DateTimeOffset Ahora { get; }
}

/// <summary>
/// Envía el XML firmado al servicio sendBill de SUNAT y devuelve su respuesta clasificada.
/// Nunca lanza por errores de red o de SUNAT: los devuelve como <see cref="ResultadoEnvio"/>.
/// </summary>
public interface IClienteSunat
{
    Task<ResultadoEnvio> EnviarAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default);

    /// <summary>
    /// Pregunta a SUNAT por un comprobante ya enviado (billConsultService, getStatusCdr) y trae su CDR
    /// si existe. Tampoco lanza por errores de red o de SUNAT.
    /// </summary>
    Task<ResultadoConsulta> ConsultarCdrAsync(string ruc, TipoComprobante tipo, string serie, int correlativo, CancellationToken ct = default);

    /// <summary>
    /// Envía un resumen o una comunicación de baja (sendSummary). SUNAT no la procesa al momento:
    /// devuelve un ticket para consultar luego, o la falla si no la recibió.
    /// </summary>
    Task<ResultadoResumen> EnviarResumenAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default);

    /// <summary>
    /// Pregunta por un ticket (getStatus). Devuelve el CDR leído si SUNAT terminó; si sigue procesando,
    /// un <see cref="TipoResultadoEnvio.FalloTemporal"/> con código 98.
    /// </summary>
    Task<ResultadoEnvio> ConsultarTicketAsync(string ticket, CancellationToken ct = default);
}

/// <summary>Respuesta de sendSummary: el ticket si SUNAT recibió el archivo; si no, la falla.</summary>
public sealed record ResultadoResumen(string? Ticket, ResultadoEnvio? Falla);

/// <summary>Calcula y verifica hashes de contraseña (lento a propósito, con sal).</summary>
public interface IHasherClaves
{
    string Hashear(string clave);

    /// <summary>
    /// True si la contraseña corresponde al hash. <paramref name="debeRehashear"/> indica que el hash
    /// usa parámetros viejos y conviene recalcularlo ahora que se conoce la contraseña.
    /// </summary>
    bool Verificar(string hash, string clave, out bool debeRehashear);
}

/// <summary>
/// Respuesta de la consulta de CDR. <see cref="Cdr"/> trae el CDR ya leído cuando SUNAT lo devolvió;
/// si no, <see cref="Codigo"/> y <see cref="Mensaje"/> dicen por qué (no existe, sin permiso, sin conexión...).
/// </summary>
public sealed record ResultadoConsulta(string? Codigo, string Mensaje, ResultadoEnvio? Cdr);
