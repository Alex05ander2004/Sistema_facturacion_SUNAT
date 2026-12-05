using Facturacion.Domain;
using Microsoft.AspNetCore.Diagnostics;

namespace Facturacion.Api;

/// <summary>
/// Una regla de negocio incumplida (factura a un DNI, serie inexistente...) es un error
/// del cliente: responde 400 con el mensaje y no se registra como falla del servidor.
/// </summary>
public sealed class ManejadorReglasDeNegocio(IProblemDetailsService problemas) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        if (ex is not DomainException) return false;

        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = ctx,
            Exception = ex,
            ProblemDetails = { Title = ex.Message, Status = StatusCodes.Status400BadRequest },
        });
    }
}
