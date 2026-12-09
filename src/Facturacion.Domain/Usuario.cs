using System.Text.RegularExpressions;

namespace Facturacion.Domain;

public enum RolUsuario
{
    /// <summary>Emite y envía comprobantes, registra clientes y productos.</summary>
    Operador,
    /// <summary>Todo lo del operador y además administra los usuarios.</summary>
    Administrador,
    /// <summary>
    /// Solo lee: no emite, no envía ni cambia nada. Pensado para integraciones como n8n,
    /// que guardan la clave en otra herramienta: si se filtra, no sirve para emitir.
    /// </summary>
    Consulta,
}

/// <summary>
/// Persona que entra al sistema. La contraseña nunca se guarda: solo su hash.
/// El sello de seguridad cambia al cambiar la contraseña o desactivar la cuenta,
/// y con eso dejan de valer las sesiones abiertas antes.
/// </summary>
public sealed partial class Usuario
{
    public const int LargoMinimoClave = 10;
    public const int MaximoIntentosFallidos = 5;
    public static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);

    public int Id { get; private set; }
    public string Nombre { get; private set; } = "";
    /// <summary>Correo en minúsculas: es el nombre de usuario.</summary>
    public string Correo { get; private set; } = "";
    public string HashClave { get; private set; } = "";
    public RolUsuario Rol { get; private set; }
    public bool Activo { get; private set; } = true;
    public Guid SelloSeguridad { get; private set; } = Guid.NewGuid();
    public int IntentosFallidos { get; private set; }
    public DateTimeOffset? BloqueadoHasta { get; private set; }
    public DateTimeOffset? UltimoIngreso { get; private set; }
    public DateTimeOffset FechaCreacion { get; private set; }

    private Usuario() { }

    public static Usuario Crear(string nombre, string correo, RolUsuario rol, string hashClave, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            throw new DomainException("El nombre es obligatorio.");

        return new Usuario
        {
            Nombre = nombre.Trim(),
            Correo = NormalizarCorreo(correo),
            Rol = rol,
            HashClave = hashClave,
            FechaCreacion = ahora,
        };
    }

    public static string NormalizarCorreo(string correo)
    {
        correo = (correo ?? "").Trim().ToLowerInvariant();
        if (correo.Length > 200 || !CorreoRegex().IsMatch(correo))
            throw new DomainException("El correo no es válido.");
        return correo;
    }

    /// <summary>Reglas mínimas de contraseña. Se valida antes de calcular el hash.</summary>
    public static void ValidarClave(string clave)
    {
        if (string.IsNullOrEmpty(clave) || clave.Length < LargoMinimoClave)
            throw new DomainException($"La contraseña debe tener al menos {LargoMinimoClave} caracteres.");
        if (clave.Length > 128)
            throw new DomainException("La contraseña no puede tener más de 128 caracteres.");
        if (clave.Distinct().Count() < 4)
            throw new DomainException("La contraseña es demasiado simple: usa caracteres variados.");
    }

    public bool EstaBloqueado(DateTimeOffset ahora) => BloqueadoHasta > ahora;

    /// <summary>Tras <see cref="MaximoIntentosFallidos"/> fallos seguidos, la cuenta se bloquea un rato.</summary>
    public void RegistrarIngresoFallido(DateTimeOffset ahora)
    {
        IntentosFallidos++;
        if (IntentosFallidos >= MaximoIntentosFallidos)
        {
            BloqueadoHasta = ahora + DuracionBloqueo;
            IntentosFallidos = 0;
        }
    }

    public void RegistrarIngreso(DateTimeOffset ahora)
    {
        IntentosFallidos = 0;
        BloqueadoHasta = null;
        UltimoIngreso = ahora;
    }

    /// <summary>Cambia el hash sin cerrar sesiones: el algoritmo se actualizó, la contraseña es la misma.</summary>
    public void ActualizarHash(string hashClave) => HashClave = hashClave;

    public void CambiarClave(string hashClave)
    {
        HashClave = hashClave;
        IntentosFallidos = 0;
        BloqueadoHasta = null;
        SelloSeguridad = Guid.NewGuid();
    }

    public void CambiarEstado(bool activo)
    {
        if (Activo == activo) return;
        Activo = activo;
        SelloSeguridad = Guid.NewGuid();
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex CorreoRegex();
}
