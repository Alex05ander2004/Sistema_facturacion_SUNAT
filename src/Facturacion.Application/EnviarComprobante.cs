using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

/// <summary>
/// Caso de uso: enviar a SUNAT un comprobante pendiente y guardar su respuesta (CDR).
/// El comprobante queda bloqueado mientras dura el envío, así nunca se manda dos veces a la vez.
/// </summary>
public sealed class EnviarComprobante(IFacturacionDbContext db, IClienteSunat sunat, IReloj reloj)
{
    /// <summary>
    /// Envía el comprobante. Si <paramref name="soloSiPendiente"/> es true y otro proceso
    /// ya lo envió, no hace nada; si es false, avisa con una <see cref="DomainException"/>.
    /// </summary>
    public Task<Comprobante> EjecutarAsync(int id, bool soloSiPendiente = false, CancellationToken ct = default) =>
        db.ConComprobanteBloqueadoAsync(id, async comprobante =>
        {
            if ((comprobante.Estado != EstadoSunat.Pendiente || comprobante.PorResumen) && soloSiPendiente)
                return comprobante;
            if (comprobante.PorResumen)
                throw new DomainException(
                    $"{comprobante.Numero} se informa a SUNAT en el resumen diario de su fecha, no por su cuenta. Envía ese resumen.");
            if (comprobante.Estado != EstadoSunat.Pendiente)
                throw new DomainException($"El comprobante {comprobante.Numero} ya fue enviado a SUNAT (estado {comprobante.Estado}).");
            if (comprobante.XmlFirmado is null)
                throw new DomainException($"El comprobante {comprobante.Numero} no tiene XML firmado.");

            var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync(ct);
            var resultado = await sunat.EnviarAsync(comprobante.NombreArchivo(ruc), comprobante.XmlFirmado, ct);

            comprobante.RegistrarEnvio(resultado, reloj.Ahora);
            await db.SaveChangesAsync(ct);
            return comprobante;
        }, ct);

    /// <summary>Ids de los comprobantes pendientes cuyo próximo intento ya venció, los más antiguos primero.</summary>
    public Task<List<int>> PendientesAsync(int maximo, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora;
        return db.Comprobantes
            .Where(c => c.Estado == EstadoSunat.Pendiente && !c.PorResumen && (c.ProximoIntento == null || c.ProximoIntento <= ahora))
            .OrderBy(c => c.Id)
            .Select(c => c.Id)
            .Take(maximo)
            .ToListAsync(ct);
    }
}
