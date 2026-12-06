using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class PanelTests : IAsyncLifetime
{
    private readonly ApiDePrueba _api;
    private HttpClient _http = null!;

    public PanelTests(ApiDePrueba api) => _api = api;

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

    private Task<JsonElement> Panel() => _http.GetFromJsonAsync<JsonElement>("/api/panel");

    private async Task<int> Emitir(string serie, int cliente, bool enviar, params (int Producto, decimal Cantidad)[] items)
    {
        var r = await _http.PostAsJsonAsync("/api/comprobantes", new
        {
            serie,
            clienteId = cliente,
            items = items.Select(i => new { productoId = i.Producto, cantidad = i.Cantidad }),
        });
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        if (enviar) (await _http.PostAsync($"/api/comprobantes/{id}/enviar", null)).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>Total e IGV de una moneda en un periodo del panel (cero si no hay ventas en ella).</summary>
    private static (decimal Total, decimal Igv) Ventas(JsonElement periodo, string moneda)
    {
        foreach (var m in periodo.GetProperty("porMoneda").EnumerateArray())
            if (m.GetProperty("moneda").GetString() == moneda)
                return (m.GetProperty("total").GetDecimal(), m.GetProperty("igv").GetDecimal());
        return (0, 0);
    }

    private static decimal TotalDelDia(JsonElement dia, string moneda) =>
        dia.GetProperty("totales").EnumerateArray()
            .Where(t => t.GetProperty("moneda").GetString() == moneda)
            .Sum(t => t.GetProperty("total").GetDecimal());

    [Fact]
    public async Task Suma_las_ventas_por_moneda_y_las_notas_de_credito_restan()
    {
        var antes = await Panel();

        // S/ 116.00 (IGV 17.69), menos una nota de crédito por un café de S/ 8.00 (IGV 1.22), y US$ 100.00 (IGV 15.25).
        var factura = await Emitir("F001", Semilla.ClienteRuc, true, (Semilla.Cafe, 2m), (Semilla.Catering, 1m));
        var nota = await _http.PostAsJsonAsync($"/api/comprobantes/{factura}/notas-credito", new
        {
            motivo = "DevolucionPorItem",
            sustento = "El cliente devolvió un café",
            items = new[] { new { orden = 1, cantidad = 1m } },
        });
        nota.EnsureSuccessStatusCode();
        await Emitir("F001", Semilla.ClienteRuc, true, (Semilla.Licencia, 1m));

        var despues = await Panel();

        foreach (var periodo in new[] { "dia", "mes" })
        {
            var (solesAntes, igvSolesAntes) = Ventas(antes.GetProperty(periodo), "PEN");
            var (soles, igvSoles) = Ventas(despues.GetProperty(periodo), "PEN");
            Assert.Equal(108.00m, soles - solesAntes);
            Assert.Equal(16.47m, igvSoles - igvSolesAntes);

            var (dolaresAntes, igvDolaresAntes) = Ventas(antes.GetProperty(periodo), "USD");
            var (dolares, igvDolares) = Ventas(despues.GetProperty(periodo), "USD");
            Assert.Equal(100.00m, dolares - dolaresAntes);
            Assert.Equal(15.25m, igvDolares - igvDolaresAntes);

            Assert.Equal(3, despues.GetProperty(periodo).GetProperty("comprobantes").GetInt32()
                            - antes.GetProperty(periodo).GetProperty("comprobantes").GetInt32());
        }

        var dias = despues.GetProperty("ultimosDias");
        Assert.Equal(30, dias.GetArrayLength());
        var hoy = dias[dias.GetArrayLength() - 1];
        Assert.Equal(despues.GetProperty("hoy").GetString(), hoy.GetProperty("fecha").GetString());
        Assert.Equal(108.00m, TotalDelDia(hoy, "PEN") - TotalDelDia(antes.GetProperty("ultimosDias")[29], "PEN"));
    }

    [Fact]
    public async Task Cuenta_lo_que_falta_enviar()
    {
        var antes = (await Panel()).GetProperty("atencion").GetProperty("pendientes").GetInt32();

        await Emitir("B001", Semilla.ClientesVarios, false, (Semilla.Cafe, 1m));

        var atencion = (await Panel()).GetProperty("atencion");
        Assert.Equal(antes + 1, atencion.GetProperty("pendientes").GetInt32());
    }
}
