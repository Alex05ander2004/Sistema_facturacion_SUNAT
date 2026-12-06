using Facturacion.Domain;

namespace Facturacion.UnitTests;

public class ComprobanteTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 4);
    private static Cliente ClienteRuc() => Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);
    private static Cliente ClienteVarios() => Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null);

    [Fact]
    public void Calcula_valor_de_venta_igv_y_total_por_linea_y_en_total()
    {
        var serie = Serie.Crear(TipoComprobante.Factura, "F001");
        var producto = Producto.Crear("P1", "Producto", "NIU", 50m);

        var c = Comprobante.Emitir(serie, ClienteRuc(), Hoy, [(producto, 2m)]);

        var linea = Assert.Single(c.Lineas);
        Assert.Equal(100.00m, linea.ValorVenta);
        Assert.Equal(18.00m, linea.Igv);
        Assert.Equal(59.00m, linea.PrecioUnitario);
        Assert.Equal(100.00m, c.TotalGravado);
        Assert.Equal(18.00m, c.TotalIgv);
        Assert.Equal(118.00m, c.Total);
    }

    [Fact]
    public void Los_totales_suman_las_lineas_ya_redondeadas()
    {
        // 3 × 0.3333 = 0.9999 → 1.00 por línea. Redondear la suma total daría otro resultado.
        var serie = Serie.Crear(TipoComprobante.Factura, "F001");
        var p = Producto.Crear("P1", "Caramelo", "NIU", 0.3333m);

        var c = Comprobante.Emitir(serie, ClienteRuc(), Hoy, [(p, 3m), (p, 3m), (p, 3m)]);

        Assert.All(c.Lineas, l => Assert.Equal(1.00m, l.ValorVenta));
        Assert.Equal(3.00m, c.TotalGravado);
        Assert.Equal(0.54m, c.TotalIgv);
    }

    [Theory]
    // Precio con IGV de S/ 100.00 (valor 84.7458): antes salía 84.75 + 15.26 = 100.01.
    [InlineData(84.7458, 1, 84.75, 15.25, 100.00)]
    [InlineData(84.7458, 3, 254.24, 45.76, 300.00)]
    [InlineData(84.7458, 100, 8474.58, 1525.42, 10000.00)]
    // Café a S/ 8.00.
    [InlineData(6.7797, 7, 47.46, 8.54, 56.00)]
    public void Un_producto_gravado_cobra_cantidad_por_precio_con_igv(
        double valor, double cantidad, double valorVenta, double igv, double total)
    {
        var p = Producto.Crear("P1", "Producto", "NIU", (decimal)valor);

        var c = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ClienteRuc(), Hoy, [(p, (decimal)cantidad)]);

        Assert.Equal((decimal)valorVenta, c.TotalGravado);
        Assert.Equal((decimal)igv, c.TotalIgv);
        Assert.Equal((decimal)total, c.Total);
        // El IGV queda a menos de un céntimo del 18 % del valor: dentro de lo que valida SUNAT.
        Assert.True(Math.Abs(c.TotalIgv - c.TotalGravado * Montos.TasaIgv) < 0.01m);
    }

    [Fact]
    public void Redondea_el_punto_medio_hacia_arriba()
    {
        Assert.Equal(0.13m, Montos.Redondear(0.125m));
        Assert.Equal(2.35m, Montos.Redondear(2.345m));
    }

    [Fact]
    public void Una_factura_exige_cliente_con_ruc()
    {
        var serie = Serie.Crear(TipoComprobante.Factura, "F001");
        var p = Producto.Crear("P1", "Producto", "NIU", 10m);
        var cliente = Cliente.Crear(TipoDocumentoIdentidad.Dni, "12345678", "PERSONA", null);

        var ex = Assert.Throws<DomainException>(() => Comprobante.Emitir(serie, cliente, Hoy, [(p, 1m)]));
        Assert.Contains("RUC", ex.Message);
    }

    [Fact]
    public void Una_boleta_mayor_a_700_soles_exige_identificar_al_comprador()
    {
        var serie = Serie.Crear(TipoComprobante.Boleta, "B001");
        var p = Producto.Crear("P1", "Televisor", "NIU", 1000m);

        Assert.Throws<DomainException>(() => Comprobante.Emitir(serie, ClienteVarios(), Hoy, [(p, 1m)]));
    }

    [Fact]
    public void Una_boleta_pequena_puede_emitirse_sin_documento()
    {
        var serie = Serie.Crear(TipoComprobante.Boleta, "B001");
        var p = Producto.Crear("P1", "Café", "NIU", 6.7797m);

        var c = Comprobante.Emitir(serie, ClienteVarios(), Hoy, [(p, 1m)]);

        Assert.Equal("-", c.ClienteNumeroDocumento);
        Assert.Equal(8.00m, c.Total);
    }

    [Fact]
    public void Asigna_correlativos_consecutivos_y_no_consume_numero_si_falla()
    {
        var serie = Serie.Crear(TipoComprobante.Factura, "F001");
        var p = Producto.Crear("P1", "Producto", "NIU", 10m);
        var dni = Cliente.Crear(TipoDocumentoIdentidad.Dni, "12345678", "PERSONA", null);

        var primero = Comprobante.Emitir(serie, ClienteRuc(), Hoy, [(p, 1m)]);
        Assert.Throws<DomainException>(() => Comprobante.Emitir(serie, dni, Hoy, [(p, 1m)]));
        var segundo = Comprobante.Emitir(serie, ClienteRuc(), Hoy, [(p, 1m)]);

        Assert.Equal("F001-1", primero.Numero);
        Assert.Equal("F001-2", segundo.Numero);
        Assert.Equal("20000000001-01-F001-2", segundo.NombreArchivo("20000000001"));
    }

    [Theory]
    [InlineData(TipoComprobante.Factura, "B001")]
    [InlineData(TipoComprobante.Boleta, "F001")]
    [InlineData(TipoComprobante.Factura, "F01")]
    public void Rechaza_series_que_no_corresponden_al_tipo(TipoComprobante tipo, string codigo)
    {
        Assert.Throws<DomainException>(() => Serie.Crear(tipo, codigo));
    }

    [Theory]
    [InlineData(TipoDocumentoIdentidad.Ruc, "12345678901")]
    [InlineData(TipoDocumentoIdentidad.Ruc, "2000000000")]
    [InlineData(TipoDocumentoIdentidad.Dni, "1234567")]
    public void Rechaza_documentos_mal_formados(TipoDocumentoIdentidad tipo, string numero)
    {
        Assert.Throws<DomainException>(() => Cliente.Crear(tipo, numero, "NOMBRE", null));
    }
}
