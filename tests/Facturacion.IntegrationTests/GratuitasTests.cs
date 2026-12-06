using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class GratuitasTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public GratuitasTests(ApiDePrueba api) => _api = api;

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

    [Fact]
    public async Task Una_bonificacion_va_con_su_valor_referencial_y_no_se_cobra()
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie = "F001",
            clienteId = Semilla.ClienteRuc,
            items = new object[]
            {
                new { productoId = Semilla.Catering, cantidad = 2m },
                new { productoId = Semilla.Cafe, cantidad = 3m, gratuita = true },
                new { productoId = Semilla.Libro, cantidad = 1m, gratuita = true },
            },
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var c = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(200m, c.GetProperty("total").GetDecimal());
        // 3 cafés (valor S/ 6.78 cada uno) y un libro exonerado de S/ 45.
        Assert.Equal(65.34m, c.GetProperty("totalGratuito").GetDecimal());
        var lineas = c.GetProperty("lineas").EnumerateArray().ToList();
        Assert.False(lineas[0].GetProperty("gratuita").GetBoolean());
        Assert.Equal(["10", "15", "21"], lineas.Select(l => l.GetProperty("codigoAfectacion").GetString()));

        var id = c.GetProperty("id").GetInt32();
        var xml = await _http.GetStringAsync($"/api/comprobantes/{id}/xml");
        Assert.Contains("<cbc:PriceTypeCode>02</cbc:PriceTypeCode>", xml);
        Assert.Contains("<cbc:ID>9996</cbc:ID>", xml);
        Assert.NotEmpty(await _http.GetByteArrayAsync($"/api/comprobantes/{id}/pdf"));
    }
}
