using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Facturacion.Api;

public sealed class OpcionesAutenticacion
{
    /// <summary>Clave para firmar los tokens (HMAC-SHA256). Al menos 32 caracteres; secreta.</summary>
    public string ClaveJwt { get; set; } = "";
    public int DuracionHoras { get; set; } = 8;
    /// <summary>Intentos de ingreso permitidos por minuto desde una misma dirección.</summary>
    public int IngresosPorMinuto { get; set; } = 20;
    public AdministradorInicial AdministradorInicial { get; set; } = new();
}

/// <summary>Cuenta que se crea al arrancar si la base no tiene ningún usuario.</summary>
public sealed class AdministradorInicial
{
    public string Nombre { get; set; } = "Administrador";
    public string Correo { get; set; } = "";
    public string Clave { get; set; } = "";
}

public sealed record SolicitudIngreso([Required] string Correo, [Required] string Clave);

public sealed record SolicitudCambioClave([Required] string ClaveActual, [Required] string ClaveNueva);

public sealed record UsuarioNuevo([Required] string Nombre, [Required] string Correo, RolUsuario Rol, [Required] string Clave);

public sealed record CambioEstado(bool Activo);

public sealed record UsuarioVista(
    int Id, string Nombre, string Correo, RolUsuario Rol, bool Activo, DateTimeOffset? UltimoIngreso)
{
    public static UsuarioVista Desde(Usuario u) => new(u.Id, u.Nombre, u.Correo, u.Rol, u.Activo, u.UltimoIngreso);
}

public sealed record Sesion(string Token, DateTimeOffset Expira, UsuarioVista Usuario);

/// <summary>Emite el token de sesión (JWT firmado) con el id, el rol y el sello de seguridad.</summary>
public sealed class EmisorTokens(IOptions<OpcionesAutenticacion> opciones, IReloj reloj)
{
    public const string Emisor = "facturacion-api";
    public const string ClaimSello = "sello";

    public Sesion Emitir(Usuario u)
    {
        var o = opciones.Value;
        var expira = reloj.Ahora.AddHours(o.DuracionHoras);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Emisor,
            Audience = Emisor,
            Expires = expira.UtcDateTime,
            IssuedAt = reloj.Ahora.UtcDateTime,
            NotBefore = reloj.Ahora.UtcDateTime,
            SigningCredentials = new SigningCredentials(Clave(o), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Name, u.Nombre),
                new Claim(JwtRegisteredClaimNames.Email, u.Correo),
                new Claim("rol", u.Rol.ToString()),
                new Claim(ClaimSello, u.SelloSeguridad.ToString()),
            ]),
        });
        return new Sesion(token, expira, UsuarioVista.Desde(u));
    }

    public static SymmetricSecurityKey Clave(OpcionesAutenticacion o) => new(Encoding.UTF8.GetBytes(o.ClaveJwt));
}

public static class ConfiguracionSesion
{
    public const string PoliticaAdministrador = "Administrador";
    public const string LimiteIngreso = "ingreso";

    public static IServiceCollection AddSesiones(this IServiceCollection services, IConfiguration config)
    {
        var seccion = config.GetSection("Autenticacion");
        var opciones = seccion.Get<OpcionesAutenticacion>() ?? new();
        if (Encoding.UTF8.GetByteCount(opciones.ClaveJwt) < 32)
            throw new InvalidOperationException(
                "Falta Autenticacion:ClaveJwt o tiene menos de 32 caracteres. Configúrala con un valor secreto y aleatorio.");

        services.Configure<OpcionesAutenticacion>(seccion);
        services.AddSingleton<EmisorTokens>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = EmisorTokens.Emisor,
                ValidAudience = EmisorTokens.Emisor,
                IssuerSigningKey = EmisorTokens.Clave(opciones),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                NameClaimType = JwtRegisteredClaimNames.Name,
                RoleClaimType = "rol",
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            // El token es válido por firma, pero además la cuenta debe seguir activa y con el mismo
            // sello: así desactivar a alguien o cambiar la contraseña cierra sus sesiones al instante.
            o.Events = new JwtBearerEvents
            {
                OnTokenValidated = async ctx =>
                {
                    var id = int.TryParse(ctx.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var n) ? n : 0;
                    var sello = Guid.TryParse(ctx.Principal?.FindFirstValue(EmisorTokens.ClaimSello), out var g) ? g : Guid.Empty;
                    var db = ctx.HttpContext.RequestServices.GetRequiredService<FacturacionDbContext>();
                    var vigente = await db.Usuarios.AsNoTracking().AnyAsync(u =>
                        u.Id == id && u.Activo && u.SelloSeguridad == sello, ctx.HttpContext.RequestAborted);
                    if (!vigente) ctx.Fail("La sesión ya no es válida.");
                },
            };
        });

        services.AddAuthorizationBuilder()
            // Todo endpoint pide sesión salvo los marcados con AllowAnonymous. Una cuenta de consulta
            // solo puede leer (GET): cualquier otra cosa le responde 403. Lo de administradores ya la excluye.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                .RequireAssertion(ctx => !ctx.User.IsInRole(nameof(RolUsuario.Consulta))
                    || ctx.Resource is HttpContext http && (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)))
                .Build())
            .AddPolicy(PoliticaAdministrador, p => p.RequireRole(nameof(RolUsuario.Administrador)));

        // Frena la adivinanza de contraseñas desde una misma dirección. El bloqueo por cuenta
        // (5 intentos) está en el dominio; esto cubre a quien prueba muchas cuentas distintas.
        services.AddRateLimiter(r =>
        {
            r.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            r.AddPolicy(LimiteIngreso, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocido",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = opciones.IngresosPorMinuto, Window = TimeSpan.FromMinutes(1) }));
        });
        return services;
    }

    public static int IdUsuario(this ClaimsPrincipal u) => int.Parse(u.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    public static void MapSesiones(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Sesión");

        auth.MapPost("/ingresar", async (SolicitudIngreso s, Autenticacion autenticacion, EmisorTokens tokens, CancellationToken ct) =>
            {
                var r = await autenticacion.IngresarAsync(s.Correo, s.Clave, ct);
                return r.Usuario is { } u
                    ? Results.Ok(tokens.Emitir(u))
                    : Results.Problem(title: r.Error, statusCode: StatusCodes.Status401Unauthorized);
            })
            .AllowAnonymous()
            .RequireRateLimiting(LimiteIngreso)
            .WithSummary("Iniciar sesión")
            .WithDescription("Devuelve un token para enviar en la cabecera Authorization: Bearer <token>. "
                + "Tras 5 intentos fallidos la cuenta se bloquea 15 minutos.");

        auth.MapGet("/yo", async (ClaimsPrincipal yo, FacturacionDbContext db) =>
                UsuarioVista.Desde(await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == yo.IdUsuario())))
            .WithSummary("Usuario de la sesión actual");

        auth.MapPost("/clave", async (SolicitudCambioClave s, ClaimsPrincipal yo, Autenticacion autenticacion,
                    EmisorTokens tokens, CancellationToken ct) =>
                tokens.Emitir(await autenticacion.CambiarClaveAsync(yo.IdUsuario(), s.ClaveActual, s.ClaveNueva, ct)))
            .WithSummary("Cambiar mi contraseña")
            .WithDescription("Cierra las demás sesiones y devuelve un token nuevo para seguir en esta.");

        var usuarios = app.MapGroup("/api/usuarios").WithTags("Usuarios").RequireAuthorization(PoliticaAdministrador);

        usuarios.MapGet("/", async (FacturacionDbContext db) =>
                (await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).ToListAsync()).Select(UsuarioVista.Desde))
            .WithSummary("Lista de usuarios (solo administradores)");

        usuarios.MapPost("/", async (UsuarioNuevo n, Autenticacion autenticacion, CancellationToken ct) =>
            {
                var u = await autenticacion.CrearUsuarioAsync(n.Nombre, n.Correo, n.Rol, n.Clave, ct);
                return Results.Created($"/api/usuarios/{u.Id}", UsuarioVista.Desde(u));
            })
            .WithSummary("Crear un usuario (solo administradores)");

        usuarios.MapPut("/{id:int}/estado", async (int id, CambioEstado c, ClaimsPrincipal yo, Autenticacion autenticacion,
                    CancellationToken ct) =>
                UsuarioVista.Desde(await autenticacion.CambiarEstadoAsync(id, c.Activo, yo.IdUsuario(), ct)))
            .WithSummary("Activar o desactivar un usuario (solo administradores)")
            .WithDescription("Desactivar cierra al instante las sesiones abiertas de esa cuenta.");
    }

    /// <summary>Crea el administrador inicial si la base no tiene usuarios y la configuración lo define.</summary>
    public static async Task CrearAdministradorInicialAsync(this WebApplication app)
    {
        var admin = app.Services.GetRequiredService<IOptions<OpcionesAutenticacion>>().Value.AdministradorInicial;
        if (string.IsNullOrWhiteSpace(admin.Correo) || string.IsNullOrWhiteSpace(admin.Clave)) return;

        using var scope = app.Services.CreateScope();
        var creado = await scope.ServiceProvider.GetRequiredService<Autenticacion>()
            .CrearAdministradorInicialAsync(admin.Nombre, admin.Correo, admin.Clave);
        if (creado)
            app.Logger.LogInformation("Se creó el administrador inicial {Correo}. Cambia su contraseña al entrar.", admin.Correo);
    }
}
