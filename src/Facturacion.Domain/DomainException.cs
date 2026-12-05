namespace Facturacion.Domain;

/// <summary>
/// Error de regla de negocio. La API lo traduce a una respuesta 400 con el mensaje.
/// </summary>
public sealed class DomainException(string message) : Exception(message);
