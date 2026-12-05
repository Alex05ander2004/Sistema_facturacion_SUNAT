using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Facturacion.Domain;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class ComunicacionBajaTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public ComunicacionBajaTests(ApiDePrueba api) => _api = api;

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

    private async Task<(int Id, string Numero)> Aceptado(string serie = "F001", int cliente = Semilla.ClienteRuc)
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes",
            new { serie, clienteId = cliente, items = new[] { new { productoId = Semilla.Cafe, cantidad = 1m } } });
        r.EnsureSuccessStatusCode();
        var c = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = c.GetProperty("id").GetInt32();
        (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        return (id, c.GetProperty("numero").GetString()!);
    }

    private Task<HttpResponseMessage> DarDeBaja(int id, string motivo = "Error en el precio") =>
        _http.PostAsJsonAsync($"/api/comprobantes/{id}/baja", new { motivo });

    private Task<JsonElement> Detalle(int id) => _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");

    [Fact]
    public async Task Se_envia_se_acepta_y_el_comprobante_queda_dado_de_baja()
    {
        var (id, numero) = await Aceptado();

        var r = await DarDeBaja(id);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var baja = await r.Content.ReadFromJsonAsync<JsonElement>();
        var ra = baja.GetProperty("identificador").GetString()!;
        Assert.Matches(@"^RA-\d{8}-\d+$", ra);
        Assert.Equal("Aceptada", baja.GetProperty("estado").GetString());
        Assert.Equal(numero, baja.GetProperty("comprobanteNumero").GetString());
        Assert.True(baja.GetProperty("tieneCdr").GetBoolean());
        Assert.Contains($"20000000001-{ra}", _api.Sunat.Resumenes);

        var c = await Detalle(id);
        Assert.Equal("Anulado", c.GetProperty("estado").GetString());
        Assert.False(c.GetProperty("bajaEnCurso").GetBoolean());
        Assert.Equal(ra, c.GetProperty("bajas")[0].GetProperty("identificador").GetString());

        var anulados = await _http.GetFromJsonAsync<JsonElement>("/api/comprobantes?estado=Anulado&tamano=100");
        Assert.Contains(anulados.EnumerateArray(), x => x.GetProperty("id").GetInt32() == id);

        var bajaId = baja.GetProperty("id").GetInt32();
        var xml = await _http.GetStringAsync($"/api/bajas/{bajaId}/xml");
        Assert.Contains("<VoidedDocuments", xml);
        Assert.Contains("SignatureValue", xml);
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync($"/api/bajas/{bajaId}/cdr")).StatusCode);

        // Dado de baja, ya no admite notas ni otra baja.
        var nota = await _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-credito",
            new { motivo = "AnulacionOperacion", sustento = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, nota.StatusCode);
        Assert.Contains("ya fue dado de baja", await Titulo(await DarDeBaja(id)));
    }

    [Fact]
    public async Task Si_sunat_sigue_procesando_queda_en_proceso_bloqueando_notas_hasta_la_consulta()
    {
        var (id, _) = await Aceptado();
        _api.Sunat.ResponderTicket = _ => new ResultadoEnvio(TipoResultadoEnvio.FalloTemporal, "98", "SUNAT aún procesa el ticket.", [], null);

        var baja = await (await DarDeBaja(id)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("EnProceso", baja.GetProperty("estado").GetString());
        Assert.StartsWith("T", baja.GetProperty("ticket").GetString());
        Assert.True((await Detalle(id)).GetProperty("bajaEnCurso").GetBoolean());
        var nota = await _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-debito", new
        {
            motivo = "OtrosConceptos", sustento = "x",
            conceptos = new[] { new { descripcion = "Penalidad", cantidad = 1m, valorUnitario = 5m, afectacion = "Inafecto" } },
        });
        Assert.Contains("baja en curso", await Titulo(nota));

        _api.Sunat.ResponderTicket = SunatFalsa.BajaAceptada;
        var r = await _http.PostAsync($"/api/bajas/{baja.GetProperty("id").GetInt32()}/procesar", null);

        Assert.Equal("Aceptada", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        Assert.Equal("Anulado", (await Detalle(id)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Si_sunat_la_rechaza_el_comprobante_sigue_vigente_y_admite_notas()
    {
        var (id, _) = await Aceptado();
        _api.Sunat.ResponderTicket = ra =>
            ResultadoEnvio.DesdeCdr("2323", "El comprobante ya fue informado", [], [7]) with { Referencia = ra };

        var baja = await (await DarDeBaja(id)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Rechazada", baja.GetProperty("estado").GetString());
        Assert.Equal("2323", baja.GetProperty("codigo").GetString());
        var c = await Detalle(id);
        Assert.Equal("Aceptado", c.GetProperty("estado").GetString());
        Assert.False(c.GetProperty("bajaEnCurso").GetBoolean());
        var nota = await _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-credito",
            new { motivo = "AnulacionOperacion", sustento = "Anulada" });
        Assert.Equal(HttpStatusCode.Created, nota.StatusCode);
    }

    [Fact]
    public async Task Las_reglas_responden_400_sin_enviar_nada()
    {
        var (boleta, _) = await Aceptado("B001", Semilla.ClientesVarios);
        var (conNota, _) = await Aceptado();
        (await _http.PostAsJsonAsync($"/api/comprobantes/{conNota}/notas-credito",
            new { motivo = "AnulacionOperacion", sustento = "Anulada" })).EnsureSuccessStatusCode();
        var (sinMotivo, _) = await Aceptado();

        Assert.Contains("resumen diario", await Titulo(await DarDeBaja(boleta)));
        Assert.Contains("notas vigentes", await Titulo(await DarDeBaja(conNota)));
        Assert.Contains("Explica", await Titulo(await DarDeBaja(sinMotivo, "  ")));
        Assert.Empty(_api.Sunat.Resumenes);
        Assert.False((await Detalle(sinMotivo)).GetProperty("bajaEnCurso").GetBoolean());
    }

    [Fact]
    public async Task Bajas_simultaneas_toman_correlativos_distintos_del_dia()
    {
        var facturas = new List<int>();
        for (var i = 0; i < 5; i++) facturas.Add((await Aceptado()).Id);

        var respuestas = await Task.WhenAll(facturas.Select(id => DarDeBaja(id)));

        var identificadores = new List<string>();
        foreach (var r in respuestas)
        {
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            identificadores.Add((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("identificador").GetString()!);
        }
        Assert.Equal(5, identificadores.Distinct().Count());
    }

    private static async Task<string> Titulo(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;
    }
}
