using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.AspNetCore.Identity;

namespace Facturacion.Infrastructure.Seguridad;

/// <summary>
/// Usa el hasher de ASP.NET Core Identity: PBKDF2 con HMAC-SHA512, sal aleatoria y 100 000 iteraciones.
/// Si en el futuro sube el número de iteraciones, avisa para recalcular el hash al iniciar sesión.
/// </summary>
public sealed class HasherClaves : IHasherClaves
{
    private readonly PasswordHasher<Usuario> _hasher = new();

    public string Hashear(string clave) => _hasher.HashPassword(null!, clave);

    public bool Verificar(string hash, string clave, out bool debeRehashear)
    {
        var resultado = _hasher.VerifyHashedPassword(null!, hash, clave);
        debeRehashear = resultado == PasswordVerificationResult.SuccessRehashNeeded;
        return resultado != PasswordVerificationResult.Failed;
    }
}
