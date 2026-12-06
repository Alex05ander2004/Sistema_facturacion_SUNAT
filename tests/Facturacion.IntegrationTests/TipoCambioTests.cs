using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class TipoCambioTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public TipoCambioTests(ApiDePrueba api) => _api = api;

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

    private Task<HttpResponseMessage> Emitir(string serie, int cliente, decimal licencias, string? detraccion = null) =>
        _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie,
            clienteId = cliente,
            items = new[] { new { productoId = Semilla.Licencia, cantidad = licencias } },
            detraccion,
        });

    private static async Task<JsonElement> Leer(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task El_de_hoy_se_consulta_a_sunat_una_vez_y_queda_guardado()
    {
        var hoy = await _http.GetFromJsonAsync<JsonElement>("/api/tipo-cambio");
        var consultas = _api.TipoCambio.Consultas;
        var otraVez = await _http.GetFromJsonAsync<JsonElement>("/api/tipo-cambio");

        Assert.Equal(consultas, _api.TipoCambio.Consultas);
        Assert.Equal(hoy.GetProperty("venta").GetDecimal(), otraVez.GetProperty("venta").GetDecimal());
        Assert.Equal(hoy.GetProperty("fecha").GetString(), hoy.GetProperty("vigente").GetString());
    }

    [Fact]
    public async Task Una_venta_en_dolares_guarda_el_tipo_de_cambio_y_una_boleta_sin_documento_se_compara_en_soles()
    {
        var venta = (await _http.GetFromJsonAsync<JsonElement>("/api/tipo-cambio")).GetProperty("venta").GetDecimal();

        var factura = await Leer(await Emitir("F001", Semilla.ClienteRuc, 1m));
        Assert.Equal(venta, factura.GetProperty("tipoCambio").GetDecimal());

        // US$ 100.00 sin documento: unos S/ 350, no llega a S/ 700.
        await Leer(await Emitir("B001", Semilla.ClientesVarios, 1m));
        var mucho = await Emitir("B001", Semilla.ClientesVarios, 3m);
        Assert.Equal(HttpStatusCode.BadRequest, mucho.StatusCode);
        Assert.Contains("al tipo de cambio", (await mucho.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Una_factura_en_dolares_admite_detraccion_en_soles()
    {
        var venta = (await _http.GetFromJsonAsync<JsonElement>("/api/tipo-cambio")).GetProperty("venta").GetDecimal();

        var id = (await Leer(await Emitir("F001", Semilla.ClienteRuc, 3m, "037"))).GetProperty("id").GetInt32();

        var detalle = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        var esperado = Math.Round(Math.Round(300m * venta, 2, MidpointRounding.AwayFromZero) * 0.12m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(esperado, detalle.GetProperty("detraccion").GetProperty("monto").GetDecimal());
        var xml = await _http.GetStringAsync($"/api/comprobantes/{id}/xml");
        Assert.Contains($"<cbc:Amount currencyID=\"PEN\">{esperado:0.00}</cbc:Amount>", xml);
    }

    [Fact]
    public async Task Solo_un_administrador_registra_el_tipo_de_cambio_a_mano()
    {
        var (_, correo, clave) = await _api.CrearUsuarioAsync(_http);
        using var operador = await _api.ClienteConSesionAsync(correo, clave);
        var fecha = new DateOnly(2026, 1, 15);
        var registro = new { fecha, compra = 3.351m, venta = 3.357m };

        Assert.Equal(HttpStatusCode.Forbidden, (await operador.PutAsJsonAsync("/api/tipo-cambio", registro)).StatusCode);
        (await _http.PutAsJsonAsync("/api/tipo-cambio", registro)).EnsureSuccessStatusCode();

        // Un sábado sin publicación rige el último de la semana.
        var sabado = await _http.GetFromJsonAsync<JsonElement>("/api/tipo-cambio?fecha=2026-01-17");
        Assert.Equal("2026-01-15", sabado.GetProperty("fecha").GetString());
        Assert.Equal(3.357m, sabado.GetProperty("venta").GetDecimal());
        Assert.Equal("Manual", sabado.GetProperty("origen").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/tipo-cambio?fecha=2026-02-15")).StatusCode);

        var futuro = await _http.PutAsJsonAsync("/api/tipo-cambio", new { fecha = new DateOnly(2099, 1, 1), compra = 3.3m, venta = 3.4m });
        Assert.Equal(HttpStatusCode.BadRequest, futuro.StatusCode);
    }
}
