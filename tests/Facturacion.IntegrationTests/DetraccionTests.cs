using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class DetraccionTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public DetraccionTests(ApiDePrueba api) => _api = api;

    public async Task InitializeAsync()
    {
        _api.Sunat.Reiniciar();
        _http = await _api.ClienteConSesionAsync();
    }

    public async Task DisposeAsync()
    {
        // La siembra deja una cuenta registrada; las demás pruebas la esperan así.
        (await Cuenta("00-000-123456")).EnsureSuccessStatusCode();
        _http.Dispose();
        _api.Sunat.Reiniciar();
    }

    private Task<HttpResponseMessage> Cuenta(string? cuenta, HttpClient? http = null) =>
        (http ?? _http).PutAsJsonAsync("/api/emisor/cuenta-detracciones", new { cuenta });

    /// <summary>8 horas de catering: S/ 800.00.</summary>
    private Task<HttpResponseMessage> Emitir(string? detraccion, decimal horas = 8m) =>
        _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie = "F001",
            clienteId = Semilla.ClienteRuc,
            items = new[] { new { productoId = Semilla.Catering, cantidad = horas } },
            detraccion,
        });

    private static async Task<string> Titulo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;
    }

    [Fact]
    public async Task Emite_una_factura_con_detraccion_y_la_muestra_en_el_detalle_y_el_xml()
    {
        var r = await Emitir("037");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var detraccion = (await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}")).GetProperty("detraccion");
        Assert.Equal("037", detraccion.GetProperty("codigo").GetString());
        Assert.Equal("Demás servicios gravados con el IGV", detraccion.GetProperty("descripcion").GetString());
        Assert.Equal(12m, detraccion.GetProperty("porcentaje").GetDecimal());
        Assert.Equal(96.00m, detraccion.GetProperty("monto").GetDecimal());
        Assert.Equal("00-000-123456", detraccion.GetProperty("cuenta").GetString());

        var xml = await _http.GetStringAsync($"/api/comprobantes/{id}/xml");
        Assert.Contains("listID=\"1001\"", xml);
        Assert.Contains("<cbc:PaymentMeansID>037</cbc:PaymentMeansID>", xml);

        (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        var pdf = await _http.GetAsync($"/api/comprobantes/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
    }

    [Fact]
    public async Task Sin_detraccion_el_detalle_no_la_trae()
    {
        var r = await Emitir(null);

        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var detalle = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        Assert.Equal(JsonValueKind.Null, detalle.GetProperty("detraccion").ValueKind);
    }

    [Fact]
    public async Task Rechaza_la_detraccion_por_debajo_de_700_o_sin_cuenta_y_no_consume_numero()
    {
        var antes = await _http.GetFromJsonAsync<JsonElement>("/api/series");

        Assert.Contains("más de S/ 700.00", await Titulo(await Emitir("037", horas: 7m)));

        (await Cuenta("")).EnsureSuccessStatusCode();
        Assert.Contains("cuenta de detracciones", await Titulo(await Emitir("037")));

        var despues = await _http.GetFromJsonAsync<JsonElement>("/api/series");
        Assert.Equal(antes.ToString(), despues.ToString());
    }

    [Fact]
    public async Task Solo_un_administrador_cambia_la_cuenta_y_el_catalogo_trae_los_porcentajes()
    {
        var (_, correo, clave) = await _api.CrearUsuarioAsync(_http);
        using var operador = await _api.ClienteConSesionAsync(correo, clave);

        Assert.Equal(HttpStatusCode.Forbidden, (await Cuenta("00-111-222333", operador)).StatusCode);
        Assert.Contains("números y guiones", await Titulo(await Cuenta("BN 123")));
        var emisor = await (await Cuenta("00-111-222333")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("00-111-222333", emisor.GetProperty("cuentaDetracciones").GetString());

        var catalogo = await operador.GetFromJsonAsync<JsonElement>("/api/detracciones");
        var demas = catalogo.EnumerateArray().Single(s => s.GetProperty("codigo").GetString() == "037");
        Assert.Equal(12m, demas.GetProperty("porcentaje").GetDecimal());
    }
}
