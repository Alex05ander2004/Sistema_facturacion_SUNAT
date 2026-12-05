namespace Facturacion.Domain;

/// <summary>Catálogo 01 de SUNAT: tipo de comprobante.</summary>
public enum TipoComprobante
{
    Factura = 1,
    Boleta = 3,
}

/// <summary>Catálogo 06 de SUNAT: tipo de documento de identidad.</summary>
public enum TipoDocumentoIdentidad
{
    SinDocumento = 0,
    Dni = 1,
    Ruc = 6,
}

/// <summary>Estado del comprobante frente a SUNAT.</summary>
public enum EstadoSunat
{
    /// <summary>Generado y firmado, aún no enviado o esperando un reintento.</summary>
    Pendiente,
    /// <summary>SUNAT lo aceptó; puede tener observaciones.</summary>
    Aceptado,
    /// <summary>SUNAT lo rechazó. El número queda usado y no se puede volver a enviar.</summary>
    Rechazado,
    /// <summary>SUNAT no lo recibió y reintentar no sirve: hay que revisarlo a mano.</summary>
    Error,
}

public static class Catalogos
{
    /// <summary>Código de dos dígitos que usa SUNAT ("01", "03").</summary>
    public static string Codigo(this TipoComprobante tipo) => ((int)tipo).ToString("00");

    public static string Codigo(this TipoDocumentoIdentidad tipo) => ((int)tipo).ToString();

    /// <summary>Catálogo 51: venta interna.</summary>
    public const string TipoOperacionVentaInterna = "0101";

    /// <summary>Catálogo 07: gravado, operación onerosa.</summary>
    public const string AfectacionGravado = "10";

    /// <summary>Catálogo 05: IGV.</summary>
    public const string TributoIgv = "1000";

    /// <summary>Catálogo 03: unidad (bienes).</summary>
    public const string UnidadBienes = "NIU";

    /// <summary>Catálogo 03: unidad (servicios).</summary>
    public const string UnidadServicios = "ZZ";
}
