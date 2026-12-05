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

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Ejecuta la operación en una transacción, con la serie bloqueada para escritura.
    /// Otras emisiones de la misma serie esperan a que esta termine, así nunca
    /// obtienen el mismo correlativo.
    /// </summary>
    Task<T> ConSerieBloqueadaAsync<T>(string codigoSerie, Func<Serie, Task<T>> operacion, CancellationToken ct = default);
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

/// <summary>Fecha de "hoy" en la zona horaria de Perú, inyectable para las pruebas.</summary>
public interface IReloj
{
    DateOnly Hoy { get; }
}
