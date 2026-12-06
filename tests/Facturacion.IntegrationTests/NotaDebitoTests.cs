using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class NotaDebitoTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public NotaDebitoTests(ApiDePrueba api) => _api = api;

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

    private async Task<(int Id, string Numero)> Aceptado(string serie = "F001", int cliente = Semilla.ClienteRuc, bool enviar = true)
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes",
            new { serie, clienteId = cliente, items = new[] { new { productoId = Semilla.Cafe, cantidad = 2m } } });
        r.EnsureSuccessStatusCode();
        var c = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = c.GetProperty("id").GetInt32();
        if (enviar) (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        return (id, c.GetProperty("numero").GetString()!);
    }

    private Task<HttpResponseMessage> EmitirNota(int id, object cuerpo) => _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-debito", cuerpo);

    private static object Intereses(string? serie = null) => new
    {
        motivo = "InteresesMora",
        sustento = "Pago con 10 días de atraso",
        serie,
        conceptos = new object[]
        {
            new { descripcion = "Intereses moratorios", cantidad = 1m, valorUnitario = 4.5m, afectacion = "Inafecto" },
            new { descripcion = "Gastos de cobranza", cantidad = 1m, valorUnitario = 10m, afectacion = "Gravado" },
        },
    };

    [Fact]
    public async Task Se_emite_se_envia_y_queda_vinculada_al_comprobante()
    {
        var (id, numero) = await Aceptado();

        var r = await EmitirNota(id, Intereses());

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nota = await r.Content.ReadFromJsonAsync<JsonElement>();
        var notaId = nota.GetProperty("id").GetInt32();
        var notaNumero = nota.GetProperty("numero").GetString()!;
        Assert.StartsWith("FD01-", notaNumero);
        Assert.Equal("NotaDebito", nota.GetProperty("tipo").GetString());
        Assert.Equal(10.00m, nota.GetProperty("totalGravado").GetDecimal());
        Assert.Equal(4.50m, nota.GetProperty("totalInafecto").GetDecimal());
        Assert.Equal(16.30m, nota.GetProperty("total").GetDecimal());
        Assert.Equal("Inafecto", nota.GetProperty("lineas")[0].GetProperty("afectacion").GetString());
        var datos = nota.GetProperty("nota");
        Assert.Equal(numero, datos.GetProperty("referenciaNumero").GetString());
        Assert.Equal("01", datos.GetProperty("motivoCodigo").GetString());
        Assert.Equal("Intereses por mora", datos.GetProperty("motivoDescripcion").GetString());

        var xml = await _http.GetStringAsync($"/api/comprobantes/{notaId}/xml");
        Assert.Contains("<DebitNote", xml);
        Assert.Contains("RequestedMonetaryTotal", xml);

        (await _http.PostAsync($"/api/comprobantes/{notaId}/enviar", null)).EnsureSuccessStatusCode();
        Assert.Contains($"20000000001-08-{notaNumero}", _api.Sunat.Archivos);

        var original = await _http.GetFromJsonAsync<JsonElement>($"/api/comprobantes/{id}");
        var vinculada = Assert.Single(original.GetProperty("notas").EnumerateArray());
        Assert.Equal("NotaDebito", vinculada.GetProperty("tipo").GetString());
        Assert.Equal("InteresesMora", vinculada.GetProperty("motivo").GetString());
        // Un débito no cuenta como devolución.
        Assert.Equal(0m, original.GetProperty("lineas")[0].GetProperty("acreditado").GetDecimal());

        var pdf = await _http.GetByteArrayAsync($"/api/comprobantes/{notaId}/pdf");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task La_de_una_boleta_va_en_BD01_y_un_debito_no_impide_anularla_con_credito()
    {
        var (id, _) = await Aceptado("B001", Semilla.ClientesVarios);

        var debito = await EmitirNota(id, Intereses());
        var credito = await _http.PostAsJsonAsync($"/api/comprobantes/{id}/notas-credito",
            new { motivo = "AnulacionOperacion", sustento = "Venta anulada" });

        Assert.Equal(HttpStatusCode.Created, debito.StatusCode);
        Assert.StartsWith("BD01-", (await debito.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("numero").GetString());
        Assert.Equal(HttpStatusCode.Created, credito.StatusCode);
    }

    [Fact]
    public async Task Las_reglas_responden_400_sin_consumir_numero()
    {
        var (pendiente, _) = await Aceptado(enviar: false);
        var (factura, _) = await Aceptado();
        var antes = await UltimoCorrelativo("FD01");

        var sobrePendiente = await EmitirNota(pendiente, Intereses());
        var serieAjena = await EmitirNota(factura, Intereses("BD01"));
        var sinConceptos = await EmitirNota(factura, new { motivo = "AumentoValor", sustento = "x", conceptos = Array.Empty<object>() });
        var sinAfectacion = await EmitirNota(factura, new
        {
            motivo = "AumentoValor",
            sustento = "x",
            conceptos = new[] { new { descripcion = "Ajuste", cantidad = 1m, valorUnitario = 1m } },
        });

        Assert.Contains("aceptado", await Titulo(sobrePendiente));
        Assert.Contains("empiece con F", await Titulo(serieAjena));
        Assert.Contains("al menos un concepto", await Titulo(sinConceptos));
        Assert.Contains("gravado, exonerado o inafecto", await Titulo(sinAfectacion));
        Assert.Equal(antes, await UltimoCorrelativo("FD01"));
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
