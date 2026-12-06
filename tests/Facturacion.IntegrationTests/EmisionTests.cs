using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Facturacion.IntegrationTests;

/// <summary>Ids sembrados por DatosDemo en una base vacía.</summary>
internal static class Semilla
{
    public const int Cafe = 1;          // S/ 8.00 con IGV
    public const int Catering = 3;      // S/ 100.00 con IGV
    public const int Licencia = 4;      // US$ 100.00 con IGV
    public const int Libro = 5;         // S/ 45.00, exonerado
    public const int Taller = 6;        // S/ 120.00, inafecto
    public const int ClienteRuc = 1;
    public const int ClienteDni = 2;
    public const int ClientesVarios = 3;
}

[Collection(ColeccionApi.Nombre)]
public class EmisionTests(ApiDePrueba api)
{
    private static object Solicitud(string serie, int cliente, int producto = Semilla.Cafe, decimal cantidad = 1) =>
        new { serie, clienteId = cliente, items = new[] { new { productoId = producto, cantidad } } };

    private static async Task<JsonElement> Leer(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<int> UltimoCorrelativo(HttpClient http, string serie)
    {
        var series = await http.GetFromJsonAsync<JsonElement>("/api/series");
        return series.EnumerateArray().Single(s => s.GetProperty("codigo").GetString() == serie)
            .GetProperty("ultimoCorrelativo").GetInt32();
    }

    [Fact]
    public async Task Emite_con_lineas_gravadas_exoneradas_e_inafectas()
    {
        using var http = await api.ClienteConSesionAsync();

        var r = await http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie = "F001", clienteId = Semilla.ClienteRuc,
            items = new[]
            {
                new { productoId = Semilla.Cafe, cantidad = 1m },
                new { productoId = Semilla.Libro, cantidad = 2m },
                new { productoId = Semilla.Taller, cantidad = 1m },
            },
        });

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var c = await Leer(r);
        Assert.Equal(90m, c.GetProperty("totalExonerado").GetDecimal());
        Assert.Equal(120m, c.GetProperty("totalInafecto").GetDecimal());
        Assert.Equal(1.22m, c.GetProperty("totalIgv").GetDecimal());
        Assert.Equal(218m, c.GetProperty("total").GetDecimal());
        Assert.Equal("Exonerado", c.GetProperty("lineas")[1].GetProperty("afectacion").GetString());
        var xml = await http.GetStringAsync($"/api/comprobantes/{c.GetProperty("id").GetInt32()}/xml");
        Assert.Contains("<cbc:ID>9997</cbc:ID>", xml);
        Assert.Contains("<cbc:ID>9998</cbc:ID>", xml);

        var nuevo = await http.PostAsJsonAsync("/api/productos", new
        {
            codigo = "EXO-" + Guid.NewGuid().ToString("N")[..6], descripcion = "Papa amarilla", unidadMedida = "NIU",
            valorUnitario = 4m, afectacion = "Exonerado",
        });
        Assert.Equal(HttpStatusCode.Created, nuevo.StatusCode);
        var producto = await Leer(nuevo);
        Assert.Equal("Exonerado", producto.GetProperty("afectacion").GetString());
        Assert.Equal(4m, producto.GetProperty("precioUnitario").GetDecimal());
    }

    [Fact]
    public async Task Emite_en_dolares_con_productos_en_dolares_sin_mezclar_monedas()
    {
        using var http = await api.ClienteConSesionAsync();

        var productos = await http.GetFromJsonAsync<JsonElement>("/api/productos");
        Assert.Contains(productos.EnumerateArray(), p => p.GetProperty("moneda").GetString() == "USD");

        var r = await http.PostAsJsonAsync("/api/comprobantes", Solicitud("F001", Semilla.ClienteRuc, Semilla.Licencia));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var c = await Leer(r);
        Assert.Equal("USD", c.GetProperty("moneda").GetString());
        var xml = await http.GetStringAsync($"/api/comprobantes/{c.GetProperty("id").GetInt32()}/xml");
        Assert.Contains("<cbc:DocumentCurrencyCode", xml);
        Assert.Contains(">USD</cbc:DocumentCurrencyCode>", xml);
        Assert.Contains("DÓLARES AMERICANOS", xml);

        var mezcla = await http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie = "F001", clienteId = Semilla.ClienteRuc,
            items = new[] { new { productoId = Semilla.Cafe, cantidad = 1m }, new { productoId = Semilla.Licencia, cantidad = 1m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, mezcla.StatusCode);
        // US$ 300.00 sin documento pasan de S/ 700 al tipo de cambio del día.
        var boleta = await http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie = "B001", clienteId = Semilla.ClientesVarios,
            items = new[] { new { productoId = Semilla.Licencia, cantidad = 3m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, boleta.StatusCode);

        var nuevo = await http.PostAsJsonAsync("/api/productos",
            new { codigo = "USD-" + Guid.NewGuid().ToString("N")[..6], descripcion = "Soporte", unidadMedida = "ZZ", valorUnitario = 10m, moneda = "usd" });
        Assert.Equal(HttpStatusCode.Created, nuevo.StatusCode);
        Assert.Equal("USD", (await Leer(nuevo)).GetProperty("moneda").GetString());
        var euros = await http.PostAsJsonAsync("/api/productos",
            new { codigo = "EUR-1", descripcion = "X", unidadMedida = "ZZ", valorUnitario = 10m, moneda = "EUR" });
        Assert.Equal(HttpStatusCode.BadRequest, euros.StatusCode);
    }

    [Fact]
    public async Task Emite_una_factura_con_montos_xml_firmado_y_pdf()
    {
        using var http = await api.ClienteConSesionAsync();

        var r = await http.PostAsJsonAsync("/api/comprobantes", Solicitud("F001", Semilla.ClienteRuc, cantidad: 2));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var c = await Leer(r);
        var id = c.GetProperty("id").GetInt32();
        var numero = c.GetProperty("numero").GetString()!;
        Assert.Equal(16.00m, c.GetProperty("total").GetDecimal());
        Assert.Equal(2.44m, c.GetProperty("totalIgv").GetDecimal());
        Assert.Equal(13.56m, c.GetProperty("totalGravado").GetDecimal());
        Assert.Equal("Pendiente", c.GetProperty("estado").GetString());

        var xml = await http.GetAsync($"/api/comprobantes/{id}/xml");
        Assert.Equal($"20000000001-01-{numero}.xml", xml.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(await xml.Content.ReadAsStringAsync());
        // La firma descargada se verifica con el certificado que ella misma trae (KeyInfo).
        var firma = new SignedXml(doc);
        firma.LoadXml((XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        Assert.True(firma.CheckSignature());
        Assert.Contains(c.GetProperty("hashFirma").GetString()!, doc.OuterXml);

        var pdf = await http.GetByteArrayAsync($"/api/comprobantes/{id}/pdf");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task Emisiones_simultaneas_en_la_misma_serie_reciben_numeros_seguidos_sin_repetir()
    {
        using var http = await api.ClienteConSesionAsync();
        var antes = await UltimoCorrelativo(http, "B001");
        const int cantidad = 25;

        var respuestas = await Task.WhenAll(Enumerable.Range(0, cantidad).Select(_ =>
            http.PostAsJsonAsync("/api/comprobantes", Solicitud("B001", Semilla.ClientesVarios))));

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var correlativos = new List<int>();
        foreach (var r in respuestas)
            correlativos.Add(int.Parse((await Leer(r)).GetProperty("numero").GetString()!.Split('-')[1]));

        Assert.Equal(Enumerable.Range(antes + 1, cantidad), correlativos.Order());
        Assert.Equal(antes + cantidad, await UltimoCorrelativo(http, "B001"));
    }

    [Fact]
    public async Task Un_rechazo_por_regla_de_negocio_no_consume_numero()
    {
        using var http = await api.ClienteConSesionAsync();
        var antes = await UltimoCorrelativo(http, "F001");

        var aDni = await http.PostAsJsonAsync("/api/comprobantes", Solicitud("F001", Semilla.ClienteDni));
        var bien = await http.PostAsJsonAsync("/api/comprobantes", Solicitud("F001", Semilla.ClienteRuc));

        Assert.Equal(HttpStatusCode.BadRequest, aDni.StatusCode);
        Assert.Contains("RUC", (await Leer(aDni)).GetProperty("title").GetString());
        Assert.Equal($"F001-{antes + 1}", (await Leer(bien)).GetProperty("numero").GetString());
    }

    [Theory]
    [InlineData("B001", Semilla.ClientesVarios, Semilla.Catering, 8, "700")]   // S/ 800 sin documento
    [InlineData("X999", Semilla.ClienteRuc, Semilla.Cafe, 1, "no existe")]
    [InlineData("F001", 9999, Semilla.Cafe, 1, "no existe")]
    [InlineData("F001", Semilla.ClienteRuc, 9999, 1, "no existe")]
    [InlineData("F001", Semilla.ClienteRuc, Semilla.Cafe, 0, "mayor que cero")]
    public async Task Las_reglas_de_negocio_responden_400_con_el_motivo(
        string serie, int cliente, int producto, decimal cantidad, string motivo)
    {
        using var http = await api.ClienteConSesionAsync();

        var r = await http.PostAsJsonAsync("/api/comprobantes", Solicitud(serie, cliente, producto, cantidad));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(motivo, (await Leer(r)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task La_lista_filtra_por_estado_y_pagina()
    {
        using var http = await api.ClienteConSesionAsync();
        for (var i = 0; i < 3; i++)
            (await http.PostAsJsonAsync("/api/comprobantes", Solicitud("B001", Semilla.ClientesVarios))).EnsureSuccessStatusCode();

        var pagina = await http.GetFromJsonAsync<JsonElement>("/api/comprobantes?tamano=2&estado=Pendiente");
        var aceptados = await http.GetFromJsonAsync<JsonElement>("/api/comprobantes?estado=Aceptado&tamano=100");

        Assert.Equal(2, pagina.GetArrayLength());
        Assert.All(pagina.EnumerateArray(), c => Assert.Equal("Pendiente", c.GetProperty("estado").GetString()));
        Assert.All(aceptados.EnumerateArray(), c => Assert.Equal("Aceptado", c.GetProperty("estado").GetString()));
        var ids = pagina.EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(ids.OrderDescending(), ids);
    }

    [Fact]
    public async Task Los_catalogos_rechazan_documentos_y_codigos_repetidos()
    {
        using var http = await api.ClienteConSesionAsync();
        var codigo = $"P-{Guid.NewGuid():N}"[..12];

        var p1 = await http.PostAsJsonAsync("/api/productos", new { codigo, descripcion = "Prueba", unidadMedida = "NIU", valorUnitario = 10m });
        var p2 = await http.PostAsJsonAsync("/api/productos", new { codigo, descripcion = "Otra", unidadMedida = "NIU", valorUnitario = 5m });
        var c = await http.PostAsJsonAsync("/api/clientes",
            new { tipoDocumento = "Ruc", numeroDocumento = "20000000002", razonSocial = "Duplicado", direccion = (string?)null });
        var rucInvalido = await http.PostAsJsonAsync("/api/clientes",
            new { tipoDocumento = "Ruc", numeroDocumento = "123", razonSocial = "Mal RUC", direccion = (string?)null });

        Assert.Equal(HttpStatusCode.Created, p1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, p2.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, c.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rucInvalido.StatusCode);
    }
}
