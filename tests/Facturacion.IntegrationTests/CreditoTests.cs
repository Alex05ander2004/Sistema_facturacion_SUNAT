using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class CreditoTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;
    private DateOnly _hoy;

    public CreditoTests(ApiDePrueba api) => _api = api;

    public async Task InitializeAsync()
    {
        _api.Sunat.Reiniciar();
        _http = await _api.ClienteConSesionAsync();
        _hoy = DateOnly.Parse((await Panel()).GetProperty("hoy").GetString()!);
    }

    public Task DisposeAsync()
    {
        _http.Dispose();
        _api.Sunat.Reiniciar();
        return Task.CompletedTask;
    }

    private Task<JsonElement> Panel() => _http.GetFromJsonAsync<JsonElement>("/api/panel");

    private object Cuota(decimal monto, int dias) => new { monto, vencimiento = _hoy.AddDays(dias) };

    /// <summary>Horas de catering a S/ 100.00 cada una, al crédito.</summary>
    private Task<HttpResponseMessage> Emitir(decimal horas, object[]? cuotas, string serie = "F001", int? cliente = null) =>
        _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie,
            clienteId = cliente ?? Semilla.ClienteRuc,
            items = new[] { new { productoId = Semilla.Catering, cantidad = horas } },
            cuotas,
        });

    private static async Task<int> Id(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task<string> Titulo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;
    }

    private static decimal Pendiente(JsonElement panel) =>
        panel.GetProperty("porCobrar").GetProperty("porMoneda").EnumerateArray()
            .Where(m => m.GetProperty("moneda").GetString() == "PEN")
            .Sum(m => m.GetProperty("pendiente").GetDecimal());

    [Fact]
    public async Task Emite_una_factura_al_credito_con_sus_cuotas_en_el_detalle_y_el_xml()
    {
        var id = await Id(await Emitir(6m, [Cuota(200m, 30), Cuota(400m, 60)]));

        var detalle = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal("Credito", detalle.GetProperty("formaPago").GetString());
        Assert.Equal(600.00m, detalle.GetProperty("montoPendiente").GetDecimal());
        var cuotas = detalle.GetProperty("cuotas").EnumerateArray().ToList();
        Assert.Equal([200m, 400m], cuotas.Select(c => c.GetProperty("monto").GetDecimal()));
        Assert.Equal(_hoy.AddDays(60).ToString("yyyy-MM-dd"), cuotas[1].GetProperty("vencimiento").GetString());
        Assert.All(cuotas, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("fechaCobro").ValueKind));

        var xml = await _http.GetStringAsync($"/api/comprobantes/{id}/xml");
        Assert.Contains("<cbc:PaymentMeansID>Credito</cbc:PaymentMeansID>", xml);
        Assert.Contains("<cbc:PaymentMeansID>Cuota002</cbc:PaymentMeansID>", xml);

        (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync($"/api/comprobantes/{id}/pdf")).StatusCode);
    }

    [Fact]
    public async Task Sin_cuotas_queda_al_contado()
    {
        var id = await Id(await Emitir(2m, null));

        var detalle = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal("Contado", detalle.GetProperty("formaPago").GetString());
        Assert.Empty(detalle.GetProperty("cuotas").EnumerateArray());
    }

    [Fact]
    public async Task Rechaza_cuotas_que_no_cuadran_o_en_boleta_y_no_consume_numero()
    {
        var antes = await _http.GetFromJsonAsync<JsonElement>("/api/series");

        Assert.Contains("deben sumar S/ 600.00", await Titulo(await Emitir(6m, [Cuota(500m, 30)])));
        Assert.Contains("después de la fecha de emisión", await Titulo(await Emitir(6m, [Cuota(600m, 0)])));
        Assert.Contains("Solo las facturas",
            await Titulo(await Emitir(6m, [Cuota(600m, 30)], serie: "B001", cliente: Semilla.ClientesVarios)));

        var despues = await _http.GetFromJsonAsync<JsonElement>("/api/series");
        Assert.Equal(antes.ToString(), despues.ToString());
    }

    [Fact]
    public async Task Cobrar_una_cuota_la_saca_de_lo_por_cobrar_y_deshacerlo_la_devuelve()
    {
        var antes = Pendiente(await Panel());
        var id = await Id(await Emitir(3m, [Cuota(100m, 5), Cuota(200m, 40)]));

        var panel = await Panel();
        Assert.Equal(antes + 300m, Pendiente(panel));
        var proximas = panel.GetProperty("porCobrar").GetProperty("proximas").EnumerateArray()
            .Where(q => q.GetProperty("comprobanteId").GetInt32() == id).ToList();
        // Solo la que vence dentro de 30 días.
        var proxima = Assert.Single(proximas);
        Assert.Equal(1, proxima.GetProperty("cuota").GetInt32());
        Assert.Equal(2, proxima.GetProperty("totalCuotas").GetInt32());

        var cobrada = await _http.PostAsync($"/api/comprobantes/{id}/cuotas/1/cobro", null);
        Assert.Equal(HttpStatusCode.OK, cobrada.StatusCode);
        var detalle = await cobrada.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(_hoy.ToString("yyyy-MM-dd"), detalle.GetProperty("cuotas")[0].GetProperty("fechaCobro").GetString());
        Assert.Equal(antes + 200m, Pendiente(await Panel()));

        Assert.Contains("ya está cobrada", await Titulo(await _http.PostAsync($"/api/comprobantes/{id}/cuotas/1/cobro", null)));
        Assert.Contains("posterior a hoy", await Titulo(
            await _http.PostAsJsonAsync($"/api/comprobantes/{id}/cuotas/2/cobro", new { fecha = _hoy.AddDays(1) })));
        Assert.Equal(HttpStatusCode.NotFound, (await _http.PostAsync("/api/comprobantes/999999/cuotas/1/cobro", null)).StatusCode);

        (await _http.DeleteAsync($"/api/comprobantes/{id}/cuotas/1/cobro")).EnsureSuccessStatusCode();
        Assert.Equal(antes + 300m, Pendiente(await Panel()));
    }

    [Fact]
    public async Task Una_factura_al_contado_no_tiene_cuotas_que_cobrar()
    {
        var id = await Id(await Emitir(1m, null));

        Assert.Contains("al contado", await Titulo(await _http.PostAsync($"/api/comprobantes/{id}/cuotas/1/cobro", null)));
    }

    private async Task<int> FacturaAceptada(decimal horas, object[] cuotas)
    {
        var id = await Id(await Emitir(horas, cuotas));
        (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        return id;
    }

    private Task<HttpResponseMessage> Nota(int factura, object cuerpo) =>
        _http.PostAsJsonAsync($"/api/comprobantes/{factura}/notas-credito", cuerpo);

    private static async Task<List<JsonElement>> Cronograma(HttpClient http, int factura) =>
        (await http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{factura}")).GetProperty("cuotas").EnumerateArray().ToList();

    [Fact]
    public async Task El_ajuste_de_cuotas_pasa_a_regir_y_sus_cuotas_se_cobran_en_la_nota()
    {
        var factura = await FacturaAceptada(6m, [Cuota(300m, 30), Cuota(300m, 60)]);
        (await _http.PostAsync($"/api/comprobantes/{factura}/cuotas/1/cobro", null)).EnsureSuccessStatusCode();

        Assert.Contains("deben sumar S/ 300.00, lo que falta cobrar de F001-", await Titulo(await Nota(factura, new
        {
            motivo = "AjusteCuotas", sustento = "El cliente pidió más plazo", cuotas = new[] { Cuota(600m, 90) },
        })));
        var r = await Nota(factura, new
        {
            motivo = "AjusteCuotas", sustento = "El cliente pidió más plazo", cuotas = new[] { Cuota(150m, 90), Cuota(150m, 120) },
        });
        var nota = await Id(r);
        var detalleNota = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{nota}");
        Assert.Equal(0m, detalleNota.GetProperty("total").GetDecimal());
        Assert.Equal("Credito", detalleNota.GetProperty("formaPago").GetString());
        var xml = await _http.GetStringAsync($"/api/comprobantes/{nota}/xml");
        Assert.Contains("<cbc:ResponseCode>13</cbc:ResponseCode>", xml);
        Assert.Contains("<cbc:PaymentMeansID>Cuota002</cbc:PaymentMeansID>", xml);

        var cronograma = await Cronograma(_http, factura);
        Assert.Equal([factura, nota, nota], cronograma.Select(q => q.GetProperty("comprobanteId").GetInt32()));
        Assert.Equal([0m, 150m, 150m], cronograma.Select(q => q.GetProperty("porCobrar").GetDecimal()));

        // La cuota 2 de la factura ya no rige; la 1 de la nota sí, y su cobro devuelve la factura.
        Assert.Contains("ya no rige", await Titulo(await _http.PostAsync($"/api/comprobantes/{factura}/cuotas/2/cobro", null)));
        var cobrada = await _http.PostAsync($"/api/comprobantes/{nota}/cuotas/1/cobro", null);
        Assert.Equal(factura, (await cobrada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32());
        Assert.Equal(150m, (await Cronograma(_http, factura)).Sum(q => q.GetProperty("porCobrar").GetDecimal()));

        // El cobro anterior al ajuste ya está descontado: no se deshace.
        Assert.Contains("anterior al ajuste", await Titulo(await _http.DeleteAsync($"/api/comprobantes/{factura}/cuotas/1/cobro")));
    }

    [Fact]
    public async Task Una_devolucion_rebaja_lo_por_cobrar_del_panel()
    {
        var factura = await FacturaAceptada(3m, [Cuota(100m, 5), Cuota(200m, 20)]);
        var antes = Pendiente(await Panel());

        await Id(await Nota(factura, new
        {
            motivo = "DevolucionPorItem", sustento = "Se canceló una hora", items = new[] { new { orden = 1, cantidad = 1m } },
        }));

        Assert.Equal(antes - 100m, Pendiente(await Panel()));
        Assert.Equal([100m, 100m], (await Cronograma(_http, factura)).Select(q => q.GetProperty("porCobrar").GetDecimal()));
        var proxima = (await Panel()).GetProperty("porCobrar").GetProperty("proximas").EnumerateArray()
            .Single(q => q.GetProperty("comprobanteId").GetInt32() == factura && q.GetProperty("cuota").GetInt32() == 2);
        Assert.Equal(100m, proxima.GetProperty("monto").GetDecimal());
    }

    [Fact]
    public async Task El_ajuste_no_aplica_a_facturas_al_contado_y_no_consume_numero()
    {
        var factura = await FacturaAceptada(1m, []);
        var antes = await _http.GetFromJsonAsync<JsonElement>("/api/series");

        Assert.Contains("al contado", await Titulo(await Nota(factura, new
        {
            motivo = "AjusteCuotas", sustento = "Más plazo", cuotas = new[] { Cuota(100m, 30) },
        })));

        Assert.Equal(antes.ToString(), (await _http.GetFromJsonAsync<JsonElement>("/api/series")).ToString());
    }
}
