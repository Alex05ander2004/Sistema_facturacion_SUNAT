using System.Text;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;

namespace Facturacion.UnitTests;

public class PdfTests
{
    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static Comprobante Factura()
    {
        var c = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", "AV. EJEMPLO 456"),
            new DateOnly(2026, 12, 4),
            [(Producto.Crear("P1", "Tijeras", "NIU", 50m), 2m)]);
        c.RegistrarFirma("<Invoice/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");
        return c;
    }

    [Fact]
    public void El_qr_lleva_los_campos_de_sunat_en_orden_separados_por_barras()
    {
        Assert.Equal(
            "20000000001|01|F001|1|18.00|118.00|2026-12-04|6|20000000002|aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=|",
            ContenidoQr.Generar(Factura(), Emisor.Ruc));
    }

    [Fact]
    public void En_una_boleta_sin_documento_el_qr_usa_tipo_0_y_guion()
    {
        var boleta = Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Boleta, "B001"),
            Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null),
            new DateOnly(2026, 12, 4),
            [(Producto.Crear("P1", "Café", "NIU", 5m), 1m)]);

        var campos = ContenidoQr.Generar(boleta, Emisor.Ruc).Split('|');

        Assert.Equal("03", campos[1]);
        Assert.Equal("0", campos[7]);
        Assert.Equal("-", campos[8]);
    }

    [Theory]
    [InlineData(EstadoSunatPrueba.Pendiente)]
    [InlineData(EstadoSunatPrueba.Aceptado)]
    [InlineData(EstadoSunatPrueba.Rechazado)]
    public void Genera_un_pdf_de_una_pagina(EstadoSunatPrueba estado)
    {
        var c = Factura();
        if (estado == EstadoSunatPrueba.Aceptado)
            c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), DateTimeOffset.UtcNow);
        if (estado == EstadoSunatPrueba.Rechazado)
            c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("2800", "Rechazada", [], [1]), DateTimeOffset.UtcNow);

        var generador = new GeneradorPdf();
        var pdf = generador.Generar(c, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Single(generador.GenerarImagenes(c, Emisor));
    }

    public enum EstadoSunatPrueba { Pendiente, Aceptado, Rechazado }
}
