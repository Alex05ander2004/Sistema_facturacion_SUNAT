using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Facturacion.Domain;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class ResumenDiarioTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public ResumenDiarioTests(ApiDePrueba api) => _api = api;

    public async Task InitializeAsync()
    {
        _api.Sunat.Reiniciar();
        _http = await _api.ClienteConSesionAsync();
    }

    public async Task DisposeAsync()
    {
        // Las demás pruebas esperan boletas que se envían solas.
        (await Modo("Individual")).EnsureSuccessStatusCode();
        _http.Dispose();
        _api.Sunat.Reiniciar();
    }

    private Task<HttpResponseMessage> Modo(string modo, HttpClient? http = null) =>
        (http ?? _http).PutAsJsonAsync("/api/emisor/envio-boletas", new { modo });

    private async Task<JsonElement> Emitir(string serie = "B001", int cliente = Semilla.ClientesVarios)
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes",
            new { serie, clienteId = cliente, items = new[] { new { productoId = Semilla.Cafe, cantidad = 1m } } });
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private Task<JsonElement> Detalle(int id) => _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");

    private Task<HttpResponseMessage> Informar(string fecha) => _http.PostAsJsonAsync("/api/resumenes", new { fechaEmision = fecha });

    private static async Task<string> Titulo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;
    }

    [Fact]
    public async Task Solo_un_administrador_cambia_el_modo_de_envio()
    {
        var (_, correo, clave) = await _api.CrearUsuarioAsync(_http);
        using var operador = await _api.ClienteConSesionAsync(correo, clave);

        Assert.Equal(HttpStatusCode.Forbidden, (await Modo("ResumenDiario", operador)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Modo("ResumenDiario")).StatusCode);

        var emisor = await operador.GetFromJsonAsync<JsonElement>("/api/emisor");
        Assert.Equal("ResumenDiario", emisor.GetProperty("envioBoletas").GetString());
    }

    [Fact]
    public async Task Las_boletas_por_resumen_no_se_envian_solas_y_un_resumen_las_deja_aceptadas()
    {
        (await Modo("ResumenDiario")).EnsureSuccessStatusCode();
        var b1 = await Emitir();
        var b2 = await Emitir();
        var factura = await Emitir("F001", Semilla.ClienteRuc);
        var hoy = b1.GetProperty("fechaEmision").GetString()!;

        Assert.True(b1.GetProperty("porResumen").GetBoolean());
        Assert.False(factura.GetProperty("porResumen").GetBoolean());
        Assert.Contains("resumen diario", await Titulo(await _http.PostAsync($"/api/comprobantes/{b1.GetProperty("id")}/enviar", null)));
        (await _http.PostAsync($"/api/comprobantes/{factura.GetProperty("id")}/enviar", null)).EnsureSuccessStatusCode();

        var porInformar = await _http.GetFromJsonAsync<JsonElement>("/api/resumenes/por-informar");
        var deHoy = porInformar.EnumerateArray().Single(f => f.GetProperty("fechaEmision").GetString() == hoy);
        Assert.True(deHoy.GetProperty("pendientes").GetInt32() >= 2);

        var r = await Informar(hoy);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var resumen = await r.Content.ReadFromJsonAsync<JsonElement>();
        var rc = resumen.GetProperty("identificador").GetString()!;
        Assert.Matches(@"^RC-\d{8}-\d+$", rc);
        Assert.Equal("Aceptada", resumen.GetProperty("estado").GetString());
        var numeros = resumen.GetProperty("lineas").EnumerateArray().Select(l => l.GetProperty("numero").GetString()).ToList();
        Assert.Contains(b1.GetProperty("numero").GetString(), numeros);
        Assert.Contains(b2.GetProperty("numero").GetString(), numeros);
        Assert.DoesNotContain(factura.GetProperty("numero").GetString(), numeros);
        Assert.Contains($"20000000001-{rc}", _api.Sunat.Resumenes);

        var boleta = await Detalle(b1.GetProperty("id").GetInt32());
        Assert.Equal("Aceptado", boleta.GetProperty("estado").GetString());
        Assert.True(boleta.GetProperty("sunat").GetProperty("tieneCdr").GetBoolean());
        Assert.Equal(rc, boleta.GetProperty("resumenes")[0].GetProperty("identificador").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync($"/api/comprobantes/{b1.GetProperty("id")}/cdr")).StatusCode);

        var id = resumen.GetProperty("id").GetInt32();
        var xml = await _http.GetStringAsync($"/api/resumenes/{id}/xml");
        Assert.Contains("<cbc:ConditionCode>1</cbc:ConditionCode>", xml);
        Assert.Contains("SignatureValue", xml);
        var lista = await _http.GetFromJsonAsync<JsonElement>("/api/resumenes");
        Assert.Equal(rc, lista[0].GetProperty("identificador").GetString());

        // Ya informadas, no queda nada de hoy; y la baja de una de ellas toma el siguiente RC del día.
        Assert.Contains("No hay boletas", await Titulo(await Informar(hoy)));
        var baja = await (await _http.PostAsJsonAsync($"/api/comprobantes/{b2.GetProperty("id")}/baja", new { motivo = "Error" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var correlativo = int.Parse(rc[(rc.LastIndexOf('-') + 1)..]);
        Assert.Equal($"{rc[..rc.LastIndexOf('-')]}-{correlativo + 1}", baja.GetProperty("identificador").GetString());
    }

    [Fact]
    public async Task Si_sunat_rechaza_el_resumen_las_boletas_quedan_en_error_y_se_vuelven_a_informar()
    {
        (await Modo("ResumenDiario")).EnsureSuccessStatusCode();
        var b = await Emitir();
        var id = b.GetProperty("id").GetInt32();
        var hoy = b.GetProperty("fechaEmision").GetString()!;
        _api.Sunat.ResponderTicket = rc => ResultadoEnvio.DesdeCdr("2072", "Rechazado por prueba", [], [1]) with { Referencia = rc };

        var rechazado = await (await Informar(hoy)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Rechazada", rechazado.GetProperty("estado").GetString());
        var boleta = await Detalle(id);
        Assert.Equal("Error", boleta.GetProperty("estado").GetString());
        Assert.False(boleta.GetProperty("resumenEnCurso").GetBoolean());
        var deHoy = (await _http.GetFromJsonAsync<JsonElement>("/api/resumenes/por-informar")).EnumerateArray()
            .Single(f => f.GetProperty("fechaEmision").GetString() == hoy);
        Assert.Equal(1, deHoy.GetProperty("enError").GetInt32());

        _api.Sunat.ResponderTicket = ApiDePruebaRespuestas.ResumenAceptado;
        var aceptado = await (await Informar(hoy)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Aceptada", aceptado.GetProperty("estado").GetString());
        boleta = await Detalle(id);
        Assert.Equal("Aceptado", boleta.GetProperty("estado").GetString());
        Assert.Equal(2, boleta.GetProperty("resumenes").GetArrayLength());
    }

    [Fact]
    public async Task Las_boletas_emitidas_antes_del_cambio_se_siguen_enviando_solas()
    {
        var antes = await Emitir();
        (await Modo("ResumenDiario")).EnsureSuccessStatusCode();

        Assert.False(antes.GetProperty("porResumen").GetBoolean());
        var enviado = await (await _http.PostAsync($"/api/comprobantes/{antes.GetProperty("id")}/enviar", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Aceptado", enviado.GetProperty("estado").GetString());
    }
}

internal static class ApiDePruebaRespuestas
{
    public static ResultadoEnvio ResumenAceptado(string rc) =>
        ResultadoEnvio.DesdeCdr("0", $"El Resumen diario {rc}, ha sido aceptado", [], [7, 8]) with { Referencia = rc };
}
