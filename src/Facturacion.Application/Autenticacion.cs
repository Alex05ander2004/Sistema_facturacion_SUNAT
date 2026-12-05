using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Application;

public sealed record ResultadoIngreso(Usuario? Usuario, string? Error)
{
    public static ResultadoIngreso Correcto(Usuario u) => new(u, null);
    public static ResultadoIngreso Fallido(string error) => new(null, error);
}

/// <summary>
/// Casos de uso de cuentas: iniciar sesión, cambiar la contraseña y administrar usuarios.
/// Generar el token de sesión es cosa de la API; aquí solo se decide quién puede entrar.
/// </summary>
public sealed class Autenticacion(IFacturacionDbContext db, IHasherClaves hasher, IReloj reloj)
{
    public const string ErrorCredenciales = "Correo o contraseña incorrectos.";

    // Hash de una contraseña cualquiera: se verifica contra él cuando el correo no existe,
    // para que la respuesta tarde lo mismo y no delate qué correos están registrados.
    private readonly Lazy<string> _hashSenuelo = new(() => hasher.Hashear(Guid.NewGuid().ToString()));

    public async Task<ResultadoIngreso> IngresarAsync(string correo, string clave, CancellationToken ct = default)
    {
        var normalizado = (correo ?? "").Trim().ToLowerInvariant();
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Correo == normalizado, ct);
        var ahora = reloj.Ahora;

        if (usuario is null)
        {
            hasher.Verificar(_hashSenuelo.Value, clave ?? "", out _);
            return ResultadoIngreso.Fallido(ErrorCredenciales);
        }

        if (usuario.EstaBloqueado(ahora))
        {
            var minutos = (int)Math.Ceiling((usuario.BloqueadoHasta!.Value - ahora).TotalMinutes);
            return ResultadoIngreso.Fallido(
                $"La cuenta está bloqueada por varios intentos fallidos. Intenta de nuevo en {minutos} min.");
        }

        if (!hasher.Verificar(usuario.HashClave, clave ?? "", out var rehashear))
        {
            usuario.RegistrarIngresoFallido(ahora);
            await db.SaveChangesAsync(ct);
            return ResultadoIngreso.Fallido(ErrorCredenciales);
        }

        // La contraseña es correcta: recién ahí se dice que la cuenta está desactivada.
        if (!usuario.Activo)
            return ResultadoIngreso.Fallido("Esta cuenta está desactivada. Pide a un administrador que la active.");

        if (rehashear) usuario.ActualizarHash(hasher.Hashear(clave!));
        usuario.RegistrarIngreso(ahora);
        await db.SaveChangesAsync(ct);
        return ResultadoIngreso.Correcto(usuario);
    }

    /// <summary>Cambia la contraseña propia. Cierra las demás sesiones abiertas.</summary>
    public async Task<Usuario> CambiarClaveAsync(int usuarioId, string claveActual, string claveNueva, CancellationToken ct = default)
    {
        var usuario = await db.Usuarios.SingleAsync(u => u.Id == usuarioId, ct);
        if (!hasher.Verificar(usuario.HashClave, claveActual ?? "", out _))
            throw new DomainException("La contraseña actual no es correcta.");
        if (claveNueva == claveActual)
            throw new DomainException("La nueva contraseña debe ser distinta de la actual.");

        Usuario.ValidarClave(claveNueva);
        usuario.CambiarClave(hasher.Hashear(claveNueva));
        await db.SaveChangesAsync(ct);
        return usuario;
    }

    public async Task<Usuario> CrearUsuarioAsync(string nombre, string correo, RolUsuario rol, string clave, CancellationToken ct = default)
    {
        Usuario.ValidarClave(clave);
        var usuario = Usuario.Crear(nombre, correo, rol, hasher.Hashear(clave), reloj.Ahora);
        if (await db.Usuarios.AnyAsync(u => u.Correo == usuario.Correo, ct))
            throw new DomainException($"Ya existe un usuario con el correo {usuario.Correo}.");

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);
        return usuario;
    }

    /// <summary>Activa o desactiva una cuenta. Desactivar cierra sus sesiones al instante.</summary>
    public async Task<Usuario> CambiarEstadoAsync(int usuarioId, bool activo, int solicitanteId, CancellationToken ct = default)
    {
        if (usuarioId == solicitanteId && !activo)
            throw new DomainException("No puedes desactivar tu propia cuenta.");

        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Id == usuarioId, ct)
            ?? throw new DomainException($"El usuario {usuarioId} no existe.");
        usuario.CambiarEstado(activo);
        await db.SaveChangesAsync(ct);
        return usuario;
    }

    /// <summary>
    /// Si todavía no hay ningún usuario, crea el administrador con los datos de la configuración.
    /// Si ya hay usuarios no hace nada: la configuración no puede pisar una cuenta existente.
    /// </summary>
    public async Task<bool> CrearAdministradorInicialAsync(string nombre, string correo, string clave, CancellationToken ct = default)
    {
        if (await db.Usuarios.AnyAsync(ct)) return false;
        await CrearUsuarioAsync(nombre, correo, RolUsuario.Administrador, clave, ct);
        return true;
    }
}
