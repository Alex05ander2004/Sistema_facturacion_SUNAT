using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class EnvioSunatTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public EnvioSunatTests(ApiDePrueba api) => _api = api;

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

    private async Task<(int Id, string Numero)> EmitirFactura()
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes",
            new { serie = "F001", clienteId = Semilla.ClienteRuc, items = new[] { new { productoId = Semilla.Cafe, cantidad = 1 } } });
        r.EnsureSuccessStatusCode();
        var c = await r.Content.ReadFromJsonAsync<JsonElement>();
        return (c.GetProperty("id").GetInt32(), c.GetProperty("numero").GetString()!);
    }

    private async Task<JsonElement> Enviar(int id)
    {
        var r = await _http.PostAsync($"/api/comprobantes/{id}/enviar", null);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Aceptado_guarda_el_cdr_para_descargar_y_no_se_reenvia()
    {
        var (id, numero) = await EmitirFactura();
        _api.Sunat.Responder = _ => ResultadoEnvio.DesdeCdr("0", $"La Factura numero {numero}, ha sido aceptada", ["4252 - observación"], [7, 8, 9]);

        var c = await Enviar(id);

        Assert.Equal("Aceptado", c.GetProperty("estado").GetString());
        Assert.Equal("0", c.GetProperty("sunat").GetProperty("codigo").GetString());
        Assert.Equal("4252 - observación", c.GetProperty("sunat").GetProperty("observaciones")[0].GetString());
        Assert.Equal($"20000000001-01-{numero}", Assert.Single(_api.Sunat.Archivos));

        var cdr = await _http.GetAsync($"/api/comprobantes/{id}/cdr");
        Assert.Equal($"R-20000000001-01-{numero}.zip", cdr.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal([7, 8, 9], await cdr.Content.ReadAsByteArrayAsync());

        var otraVez = await _http.PostAsync($"/api/comprobantes/{id}/enviar", null);
        Assert.Equal(HttpStatusCode.BadRequest, otraVez.StatusCode);
        Assert.Equal(1, _api.Sunat.Envios);
    }

    [Fact]
    public async Task Un_rechazo_queda_registrado_con_su_codigo()
    {
        var (id, _) = await EmitirFactura();
        _api.Sunat.Responder = _ => ResultadoEnvio.DesdeCdr("2800", "El dato ingresado en el tipo de documento no es valido", [], [1]);

        var c = await Enviar(id);

        Assert.Equal("Rechazado", c.GetProperty("estado").GetString());
        Assert.Equal("2800", c.GetProperty("sunat").GetProperty("codigo").GetString());
        Assert.True(c.GetProperty("sunat").GetProperty("tieneCdr").GetBoolean());
    }

    [Fact]
    public async Task Si_sunat_no_responde_sigue_pendiente_y_luego_se_acepta()
    {
        var (id, _) = await EmitirFactura();
        _api.Sunat.Responder = _ => ResultadoEnvio.SinRespuesta("SUNAT no respondió en 30 segundos.");

        var primero = await Enviar(id);
        Assert.Equal("Pendiente", primero.GetProperty("estado").GetString());
        Assert.Equal(1, primero.GetProperty("sunat").GetProperty("intentos").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, primero.GetProperty("sunat").GetProperty("proximoIntento").ValueKind);

        _api.Sunat.Responder = _ => ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]);
        var segundo = await Enviar(id);
        Assert.Equal("Aceptado", segundo.GetProperty("estado").GetString());
        Assert.Equal(2, segundo.GetProperty("sunat").GetProperty("intentos").GetInt32());
    }

    [Fact]
    public async Task Un_error_de_sunat_detiene_los_reintentos()
    {
        var (id, _) = await EmitirFactura();
        _api.Sunat.Responder = _ => ResultadoEnvio.DesdeFalla("1033", "El comprobante fue registrado previamente con otros datos");

        var c = await Enviar(id);

        Assert.Equal("Error", c.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("sunat").GetProperty("proximoIntento").ValueKind);
    }

    [Fact]
    public async Task Envios_simultaneos_del_mismo_comprobante_llegan_a_sunat_una_sola_vez()
    {
        var (id, _) = await EmitirFactura();
        // SUNAT tarda: mientras responde, los demás pedidos chocan con el bloqueo de la fila.
        _api.Sunat.Demora = TimeSpan.FromMilliseconds(400);

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            _http.PostAsync($"/api/comprobantes/{id}/enviar", null)));

        Assert.Equal(1, _api.Sunat.Envios);
        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(respuestas.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
    }

    [Fact]
    public async Task El_envio_automatico_solo_toma_los_pendientes_cuyo_reintento_ya_vencio()
    {
        var (listo, _) = await EmitirFactura();
        var (enEspera, _) = await EmitirFactura();
        _api.Sunat.Responder = _ => ResultadoEnvio.SinRespuesta("timeout");
        await Enviar(enEspera);

        using var scope = _api.Services.CreateScope();
        var pendientes = await scope.ServiceProvider.GetRequiredService<EnviarComprobante>().PendientesAsync(1000);

        Assert.Contains(listo, pendientes);
        Assert.DoesNotContain(enEspera, pendientes);
    }

    [Fact]
    public async Task El_envio_automatico_no_reenvia_lo_que_otro_proceso_ya_envio()
    {
        var (id, _) = await EmitirFactura();
        await Enviar(id);

        using var scope = _api.Services.CreateScope();
        var c = await scope.ServiceProvider.GetRequiredService<EnviarComprobante>().EjecutarAsync(id, soloSiPendiente: true);

        Assert.Equal(EstadoSunat.Aceptado, c.Estado);
        Assert.Equal(1, _api.Sunat.Envios);
    }
}
