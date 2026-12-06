using System.Text.RegularExpressions;

namespace Facturacion.Domain;

/// <summary>La empresa que emite los comprobantes.</summary>
public sealed class Emisor
{
    public int Id { get; set; }
    public required string Ruc { get; init; }
    public required string RazonSocial { get; init; }
    public required string NombreComercial { get; init; }
    /// <summary>Código de ubigeo de seis dígitos (INEI).</summary>
    public required string Ubigeo { get; init; }
    public required string Departamento { get; init; }
    public required string Provincia { get; init; }
    public required string Distrito { get; init; }
    public required string Direccion { get; init; }
    /// <summary>
    /// Cómo se informan a SUNAT las boletas y sus notas (series B). Lo cambia el administrador; cada comprobante
    /// guarda al emitirse el modo que le tocó, así cambiarlo no altera lo ya emitido.
    /// </summary>
    public ModoEnvioBoletas EnvioBoletas { get; set; } = ModoEnvioBoletas.Individual;
    /// <summary>Cuenta de detracciones en el Banco de la Nación. Sin ella no se emiten facturas con detracción.</summary>
    public string? CuentaDetracciones { get; private set; }

    public void CambiarCuentaDetracciones(string? cuenta) =>
        CuentaDetracciones = string.IsNullOrWhiteSpace(cuenta) ? null : Detracciones.NormalizarCuenta(cuenta);
}

/// <summary>Cómo se informan a SUNAT las boletas y sus notas.</summary>
public enum ModoEnvioBoletas
{
    /// <summary>Cada una por su cuenta, con sendBill, como las facturas.</summary>
    Individual,
    /// <summary>Agrupadas por fecha de emisión en un resumen diario (RC) con estado 1, adicionar.</summary>
    ResumenDiario,
}

public sealed partial class Cliente
{
    public int Id { get; private set; }
    public TipoDocumentoIdentidad TipoDocumento { get; private set; }
    public string NumeroDocumento { get; private set; } = "";
    public string RazonSocial { get; private set; } = "";
    public string? Direccion { get; private set; }

    private Cliente() { }

    public static Cliente Crear(
        TipoDocumentoIdentidad tipo, string numero, string razonSocial, string? direccion)
    {
        numero = numero.Trim();
        var valido = tipo switch
        {
            TipoDocumentoIdentidad.Ruc => RucRegex().IsMatch(numero),
            TipoDocumentoIdentidad.Dni => DniRegex().IsMatch(numero),
            _ => true,
        };
        if (!valido)
            throw new DomainException(tipo == TipoDocumentoIdentidad.Ruc
                ? "El RUC debe tener 11 dígitos y empezar con 10, 15, 17 o 20."
                : "El DNI debe tener 8 dígitos.");
        if (string.IsNullOrWhiteSpace(razonSocial))
            throw new DomainException("El nombre o razón social es obligatorio.");

        return new Cliente
        {
            TipoDocumento = tipo,
            NumeroDocumento = tipo == TipoDocumentoIdentidad.SinDocumento ? "-" : numero,
            RazonSocial = razonSocial.Trim(),
            Direccion = string.IsNullOrWhiteSpace(direccion) ? null : direccion.Trim(),
        };
    }

    [GeneratedRegex(@"^(10|15|17|20)\d{9}$")]
    private static partial Regex RucRegex();

    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex DniRegex();
}

public sealed class Producto
{
    public int Id { get; private set; }
    public string Codigo { get; private set; } = "";
    public string Descripcion { get; private set; } = "";
    /// <summary>Unidad de medida según el catálogo 03 (NIU, ZZ...).</summary>
    public string UnidadMedida { get; private set; } = Catalogos.UnidadBienes;
    /// <summary>Valor unitario sin IGV, en la moneda del producto.</summary>
    public decimal ValorUnitario { get; private set; }
    /// <summary>Moneda en que se vende (PEN o USD). Un comprobante solo lleva productos de una moneda.</summary>
    public string Moneda { get; private set; } = Monedas.Soles;
    /// <summary>Afectación al IGV (catálogo 07): gravado, exonerado o inafecto. Solo lo gravado lleva IGV.</summary>
    public Afectacion Afectacion { get; private set; } = Afectacion.Gravado;

    private Producto() { }

    public static Producto Crear(
        string codigo, string descripcion, string unidad, decimal valorUnitario, string? moneda = null,
        Afectacion afectacion = Afectacion.Gravado)
    {
        if (!Enum.IsDefined(afectacion))
            throw new DomainException("Indica si el producto es gravado, exonerado o inafecto.");
        if (string.IsNullOrWhiteSpace(codigo) || string.IsNullOrWhiteSpace(descripcion))
            throw new DomainException("El código y la descripción del producto son obligatorios.");
        if (valorUnitario <= 0)
            throw new DomainException("El valor unitario debe ser mayor que cero.");

        return new Producto
        {
            Codigo = codigo.Trim().ToUpperInvariant(),
            Descripcion = descripcion.Trim(),
            UnidadMedida = unidad.Trim().ToUpperInvariant(),
            ValorUnitario = valorUnitario,
            Moneda = Monedas.Validar(moneda),
            Afectacion = afectacion,
        };
    }

    /// <summary>Precio unitario que paga el comprador: con IGV si es gravado; si no, igual al valor.</summary>
    public decimal PrecioUnitario => Afectacion.PrecioDesde(ValorUnitario);
}

/// <summary>
/// Serie de comprobantes (F001, B001...). Lleva el último correlativo emitido.
/// Dos emisiones simultáneas no pueden obtener el mismo número: la emisión bloquea
/// la fila de la serie (SELECT ... FOR UPDATE), y además la columna xmin de PostgreSQL
/// sirve de control de concurrencia optimista para cualquier otra modificación.
/// </summary>
public sealed partial class Serie
{
    public int Id { get; private set; }
    public TipoComprobante Tipo { get; private set; }
    public string Codigo { get; private set; } = "";
    public int UltimoCorrelativo { get; private set; }
    /// <summary>Versión de fila para concurrencia optimista.</summary>
    public uint Version { get; private set; }

    private Serie() { }

    public static Serie Crear(TipoComprobante tipo, string codigo)
    {
        codigo = codigo.Trim().ToUpperInvariant();
        // Una nota lleva la letra del comprobante que modifica: FC01 o FD01 para facturas, BC01 o BD01 para boletas.
        if (tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito)
        {
            if (!SerieRegex().IsMatch(codigo))
                throw new DomainException(tipo == TipoComprobante.NotaCredito
                    ? "La serie de una nota de crédito debe tener el formato FC01 (facturas) o BC01 (boletas)."
                    : "La serie de una nota de débito debe tener el formato FD01 (facturas) o BD01 (boletas).");
            return new Serie { Tipo = tipo, Codigo = codigo };
        }

        var prefijo = tipo == TipoComprobante.Factura ? 'F' : 'B';
        if (!SerieRegex().IsMatch(codigo) || codigo[0] != prefijo)
            throw new DomainException(
                $"La serie de una {tipo.ToString().ToLowerInvariant()} debe tener el formato {prefijo}001.");

        return new Serie { Tipo = tipo, Codigo = codigo };
    }

    public int SiguienteCorrelativo()
    {
        if (UltimoCorrelativo >= 99_999_999)
            throw new DomainException($"La serie {Codigo} llegó a su número máximo.");
        return ++UltimoCorrelativo;
    }

    [GeneratedRegex(@"^[FB][A-Z0-9]{3}$")]
    private static partial Regex SerieRegex();
}
