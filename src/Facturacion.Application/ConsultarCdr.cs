using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

public sealed record ResultadoConsultaCdr(Comprobante Comprobante, ResultadoConsulta Consulta, bool Actualizado);

/// <summary>
/// Caso de uso: preguntar a SUNAT por un comprobante cuyo destino no está claro (en Error o Pendiente)
/// y, si SUNAT tiene su CDR, guardarlo y fijar el estado real. Si SUNAT no lo tiene, el estado no cambia.
/// </summary>
public sealed class ConsultarCdr(IFacturacionDbContext db, IClienteSunat sunat, IReloj reloj)
{
    public Task<ResultadoConsultaCdr> EjecutarAsync(int id, CancellationToken ct = default) =>
        db.ConComprobanteBloqueadoAsync(id, async comprobante =>
        {
            // SUNAT solo responde esta consulta para facturas y notas de crédito o débito (tipos 01, 07 y 08).
            // Una nota de una factura va en serie F (FC01); la de una boleta, en serie B, y esa no se consulta.
            if (comprobante.Serie[0] != 'F')
                throw new DomainException(
                    "SUNAT solo permite consultar el CDR de facturas y sus notas. Una boleta se verifica en la consulta de validez de comprobantes de SUNAT.");
            if (comprobante.Estado is not (EstadoSunat.Pendiente or EstadoSunat.Error))
                throw new DomainException(
                    $"El comprobante {comprobante.Numero} ya tiene respuesta definitiva de SUNAT (estado {comprobante.Estado}).");

            var ruc = await db.Emisores.Select(e => e.Ruc).SingleAsync(ct);
            var consulta = await sunat.ConsultarCdrAsync(ruc, comprobante.Tipo, comprobante.Serie, comprobante.Correlativo, ct);

            if (consulta.Cdr is not { Tipo: TipoResultadoEnvio.Aceptado or TipoResultadoEnvio.Rechazado } cdr)
                return new ResultadoConsultaCdr(comprobante, consulta, false);

            comprobante.RegistrarConsulta(cdr, reloj.Ahora);
            await db.SaveChangesAsync(ct);
            return new ResultadoConsultaCdr(comprobante, consulta, true);
        }, ct);
}
