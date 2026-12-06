using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class NotaCreditoTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public NotaCreditoTests(ApiDePrueba api) => _api = api;

    public async Task InitializeAsync()
    {
        _api.Sunat.Reiniciar();
        _http = await _api.ClienteConSesionAsync();
    }

    public Task DisposeAsync()
    {
        _http.Dispose();
        _api.Sunat.Reiniciar();
        return Task.CompletedTask;
    }

    /// <summary>Emite y envía (SUNAT falsa acepta): 2 cafés de S/ 8 y 1 hora de catering de S/ 100.</summary>
    private async Task<(int Id, string Numero)> Aceptado(string serie = "F001", int cliente = Semilla.ClienteRuc, bool enviar = true)
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie,
            clienteId = cliente,
            items = new[] { new { productoId = Semilla.Cafe, cantidad = 2m }, new { productoId = Semilla.Catering, cantidad = 1m } },
        });
        r.EnsureSuccessStatusCode();
        var c = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = c.GetProperty("id").GetInt32();
        if (enviar) (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        return (id, c.GetProperty("numero").GetString()!);
    }

    private Task<HttpResponseMessage> EmitirNota(int id, object cuerpo) => _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-credito", cuerpo);

    private static object Devolucion(params (int Orden, decimal Cantidad)[] items) => DevolucionEn(null, items);

    private static object DevolucionEn(string? serie, params (int Orden, decimal Cantidad)[] items) => new
    {
        motivo = "DevolucionPorItem",
        sustento = "El cliente devolvió productos",
        serie,
        items = items.Select(i => new { orden = i.Orden, cantidad = i.Cantidad }),
    };

    [Fact]
    public async Task Una_devolucion_parcial_se_emite_se_envia_y_descuenta_el_saldo()
    {
        var (id, numero) = await Aceptado();

        var r = await EmitirNota(id, Devolucion((1, 1m)));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nota = await r.Content.ReadFromJsonAsync<JsonElement>();
        var notaId = nota.GetProperty("id").GetInt32();
        var notaNumero = nota.GetProperty("numero").GetString()!;
        Assert.StartsWith("FC01-", notaNumero);
        Assert.Equal("NotaCredito", nota.GetProperty("tipo").GetString());
        Assert.Equal(8.00m, nota.GetProperty("total").GetDecimal());
        Assert.Equal(numero, nota.GetProperty("nota").GetProperty("referenciaNumero").GetString());
        Assert.Equal("Devolución por ítem", nota.GetProperty("nota").GetProperty("motivoDescripcion").GetString());

        var xml = await _http.GetStringAsync($"/api/comprobantes/{notaId}/xml");
        Assert.Contains("<CreditNote", xml);
        Assert.Contains($"<cbc:ReferenceID>{numero}</cbc:ReferenceID>", xml);

        (await _http.PostAsync($"/api/comprobantes/{notaId}/enviar", null)).EnsureSuccessStatusCode();
        Assert.Contains($"20000000001-07-{notaNumero}", _api.Sunat.Archivos);

        var original = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal(1m, original.GetProperty("lineas")[0].GetProperty("acreditado").GetDecimal());
        Assert.Equal(0m, original.GetProperty("lineas")[1].GetProperty("acreditado").GetDecimal());
        var vinculada = Assert.Single(original.GetProperty("notas").EnumerateArray());
        Assert.Equal(notaNumero, vinculada.GetProperty("numero").GetString());
        Assert.Equal("Aceptado", vinculada.GetProperty("estado").GetString());

        var lista = await _http.GetFromJsonAsync<JsonElement>("/api/comprobantes?tamano=5");
        Assert.Contains(lista.EnumerateArray(), c => c.GetProperty("referencia").GetString() == numero);

        var pdf = await _http.GetByteArrayAsync($"/api/comprobantes/{notaId}/pdf");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task Notas_simultaneas_sobre_la_misma_linea_no_devuelven_mas_de_lo_vendido()
    {
        var (id, _) = await Aceptado();
        // Con dos series de notas, el bloqueo de la serie ya no basta: lo que los pone en fila es el bloqueo del original.
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FacturacionDbContext>();
            if (!await db.Series.AnyAsync(s => s.Codigo == "FC02"))
            {
                db.Series.Add(Serie.Crear(TipoComprobante.NotaCredito, "FC02"));
                await db.SaveChangesAsync();
            }
        }

        // Se vendieron 2 cafés; 6 pedidos de devolver los 2 llegan a la vez, repartidos en FC01 y FC02.
        // La firma tarda: si no hubiera bloqueo, varias notas leerían el mismo saldo antes de guardarse.
        _api.DemoraFirma = TimeSpan.FromMilliseconds(300);
        HttpResponseMessage[] respuestas;
        try
        {
            respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
                EmitirNota(id, DevolucionEn(i % 2 == 0 ? "FC01" : "FC02", (1, 2m)))));
        }
        finally
        {
            _api.DemoraFirma = TimeSpan.Zero;
        }

        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(respuestas.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        var original = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal(2m, original.GetProperty("lineas")[0].GetProperty("acreditado").GetDecimal());
    }

    [Fact]
    public async Task La_nota_de_una_boleta_va_en_serie_B_y_anula_todo()
    {
        var (id, numero) = await Aceptado("B001", Semilla.ClientesVarios);

        var r = await EmitirNota(id, new { motivo = "AnulacionOperacion", sustento = "Venta anulada" });

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nota = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("BC01-", nota.GetProperty("numero").GetString());
        var original = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal(original.GetProperty("total").GetDecimal(), nota.GetProperty("total").GetDecimal());
        Assert.Equal(original.GetProperty("totalIgv").GetDecimal(), nota.GetProperty("totalIgv").GetDecimal());
        Assert.Equal("CLIENTES VARIOS", nota.GetProperty("clienteRazonSocial").GetString());

        // Ya no queda nada que acreditar.
        var otra = await EmitirNota(id, Devolucion((2, 1m)));
        Assert.Equal(HttpStatusCode.BadRequest, otra.StatusCode);
        Assert.Contains("por completo", await otra.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Las_reglas_responden_400_sin_consumir_numero()
    {
        var (pendiente, _) = await Aceptado(enviar: false);
        var (factura, _) = await Aceptado();
        var antes = await UltimoCorrelativo("FC01");

        var sobrePendiente = await EmitirNota(pendiente, new { motivo = "AnulacionOperacion", sustento = "x" });
        var serieAjena = await EmitirNota(factura, new { motivo = "AnulacionOperacion", sustento = "x", serie = "BC01" });
        var sinSustento = await EmitirNota(factura, new { motivo = "AnulacionOperacion", sustento = "" });
        var demasiado = await EmitirNota(factura, Devolucion((2, 5m)));
        var jsonRoto = await _http.PostAsync($"/api/comprobantes/{factura}/notas-credito",
            new StringContent("{\"motivo\":", Encoding.UTF8, "application/json"));

        Assert.Contains("aceptado", await Titulo(sobrePendiente));
        Assert.Contains("empiece con F", await Titulo(serieAjena));
        Assert.Contains("Explica", await Titulo(sinSustento));
        Assert.Contains("solo quedan 1", await Titulo(demasiado));
        Assert.Equal(HttpStatusCode.BadRequest, jsonRoto.StatusCode);
        Assert.Equal(antes, await UltimoCorrelativo("FC01"));
    }

    [Fact]
    public async Task Se_consulta_el_cdr_de_una_nota_de_factura_pero_no_el_de_una_de_boleta()
    {
        var (factura, _) = await Aceptado();
        var (boleta, _) = await Aceptado("B001", Semilla.ClientesVarios);
        var notaF = (await (await EmitirNota(factura, new { motivo = "AnulacionOperacion", sustento = "x" }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var notaB = (await (await EmitirNota(boleta, new { motivo = "AnulacionOperacion", sustento = "x" }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var rF = await _http.PostAsync($"/api/comprobantes/{notaF}/consultar-cdr", null);
        var rB = await _http.PostAsync($"/api/comprobantes/{notaB}/consultar-cdr", null);

        Assert.Equal(HttpStatusCode.OK, rF.StatusCode);
        Assert.StartsWith("20000000001-07-FC01-", Assert.Single(_api.Sunat.Consultas));
        Assert.Equal(HttpStatusCode.BadRequest, rB.StatusCode);
    }

    [Fact]
    public async Task Los_descuentos_rebajan_importes_sin_devolver_unidades_y_respetan_el_saldo()
    {
        var (id, _) = await Aceptado();
        var total = (await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}")).GetProperty("total").GetDecimal();

        var r = await EmitirNota(id, new
        {
            motivo = "DescuentoPorItem", sustento = "Catering llegó tarde",
            descuentos = new[] { new { orden = 2, importe = 20m } },
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nota = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20m, nota.GetProperty("total").GetDecimal());
        Assert.Equal("Descuento por ítem", nota.GetProperty("nota").GetProperty("motivoDescripcion").GetString());
        (await _http.PostAsync($"/api/comprobantes/{nota.GetProperty("id").GetInt32()}/enviar", null)).EnsureSuccessStatusCode();

        var detalle = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        var catering = detalle.GetProperty("lineas")[1];
        Assert.Equal(0m, catering.GetProperty("acreditado").GetDecimal());
        Assert.Equal(20m, catering.GetProperty("valorAcreditado").GetDecimal() + catering.GetProperty("igvAcreditado").GetDecimal());

        var queda = total - 20m;
        Assert.Contains("menor que lo que queda",
            await Titulo(await EmitirNota(id, new { motivo = "DescuentoGlobal", sustento = "x", importe = queda })));
        Assert.Contains("ya tiene notas",
            await Titulo(await EmitirNota(id, new { motivo = "DevolucionTotal", sustento = "x" })));

        var global = await EmitirNota(id, new { motivo = "DescuentoGlobal", sustento = "Pronto pago", importe = 5.5m });
        Assert.Equal(HttpStatusCode.Created, global.StatusCode);
        var xml = await _http.GetStringAsync($"/api/comprobantes/{(await global.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32()}/xml");
        Assert.Contains("<cbc:ResponseCode>04</cbc:ResponseCode>", xml);
    }

    private async Task<int> UltimoCorrelativo(string serie)
    {
        var series = await _http.GetFromJsonAsync<JsonElement>("/api/series");
        return series.EnumerateArray().Single(s => s.GetProperty("codigo").GetString() == serie)
            .GetProperty("ultimoCorrelativo").GetInt32();
    }

    private static async Task<string> Titulo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;
    }
}
