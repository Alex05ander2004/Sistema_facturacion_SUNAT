namespace Facturacion.Domain;

/// <summary>Un servicio del Anexo 3 del SPOT: código del catálogo 54 y porcentaje que se detrae.</summary>
public sealed record ServicioDetraccion(string Codigo, string Descripcion, decimal Porcentaje);

/// <summary>
/// Sistema de Pago de Obligaciones Tributarias (SPOT, detracciones), solo para servicios (Anexo 3 de la
/// RS 183-2004/SUNAT). Quien compra deposita un porcentaje del total en la cuenta del vendedor en el Banco de
/// la Nación; la factura lo indica con el código del servicio, el porcentaje, el monto y esa cuenta.
/// </summary>
public static class Detracciones
{
    /// <summary>Por debajo de este total (con IGV) la operación no está sujeta, salvo casos que el sistema no cubre.</summary>
    public const decimal MontoMinimo = 700m;

    /// <summary>Catálogo 51: operación sujeta a detracción.</summary>
    public const string TipoOperacion = "1001";

    /// <summary>Catálogo 52: leyenda "Operación sujeta a detracción".</summary>
    public const string CodigoLeyenda = "2006";

    /// <summary>Catálogo 59: depósito en cuenta.</summary>
    public const string MedioDePago = "001";

    public const string Leyenda = "Operación sujeta a detracción";

    public static readonly IReadOnlyList<ServicioDetraccion> Servicios =
    [
        new("012", "Intermediación laboral y tercerización", 12m),
        new("019", "Arrendamiento de bienes muebles", 10m),
        new("020", "Mantenimiento y reparación de bienes muebles", 12m),
        new("021", "Movimiento de carga", 10m),
        new("022", "Otros servicios empresariales", 12m),
        new("024", "Comisión mercantil", 10m),
        new("025", "Fabricación de bienes por encargo", 10m),
        new("026", "Servicio de transporte de personas", 10m),
        new("030", "Contratos de construcción", 4m),
        new("037", "Demás servicios gravados con el IGV", 12m),
    ];

    public static ServicioDetraccion? Buscar(string? codigo) =>
        Servicios.FirstOrDefault(s => s.Codigo == codigo?.Trim());

    /// <summary>Monto que se detrae de un total: el porcentaje del servicio, a dos decimales.</summary>
    public static decimal MontoDe(decimal total, ServicioDetraccion servicio) => Montos.Redondear(total * servicio.Porcentaje / 100m);

    /// <summary>
    /// Cuenta de detracciones del Banco de la Nación tal como se imprime: solo dígitos y guiones.
    /// Lanza si no tiene esa forma.
    /// </summary>
    public static string NormalizarCuenta(string cuenta)
    {
        var limpia = cuenta.Trim();
        var digitos = limpia.Count(char.IsAsciiDigit);
        if (digitos is < 8 or > 20 || limpia.Any(ch => !char.IsAsciiDigit(ch) && ch != '-'))
            throw new DomainException("La cuenta de detracciones lleva solo números y guiones, por ejemplo 00-123-456789.");
        return limpia;
    }
}
