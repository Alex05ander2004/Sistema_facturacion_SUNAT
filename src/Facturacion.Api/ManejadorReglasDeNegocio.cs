using Facturacion.Domain;
using Microsoft.AspNetCore.Diagnostics;

namespace Facturacion.Api;

/// <summary>
/// Una regla de negocio incumplida (factura a un DNI, serie inexistente...) es un error
/// del cliente: responde 400 con el mensaje y no se registra como falla del servidor.
/// Lo mismo un cuerpo JSON mal formado.
/// </summary>
public sealed class ManejadorReglasDeNegocio(IProblemDetailsService problemas) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var titulo = ex switch
        {
            DomainException => ex.Message,
            // Cuerpo que no es JSON válido (o no en UTF-8): también es error del cliente, no del servidor.
            BadHttpRequestException => "El cuerpo del pedido no es válido. Envía JSON en UTF-8 con los campos esperados.",
            _ => null,
        };
        if (titulo is null) return false;

        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = ctx,
            Exception = ex,
            ProblemDetails = { Title = titulo, Status = StatusCodes.Status400BadRequest },
        });
    }
}
