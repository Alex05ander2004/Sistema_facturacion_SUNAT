using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Facturacion.IntegrationTests;

[Collection(ColeccionApi.Nombre)]
public class SesionTests(ApiDePrueba api)
{
    [Theory]
    [InlineData("/api/comprobantes")]
    [InlineData("/api/clientes")]
    [InlineData("/api/productos")]
    [InlineData("/api/series")]
    [InlineData("/api/usuarios")]
    [InlineData("/api/auth/yo")]
    [InlineData("/api/comprobantes/1/xml")]
    public async Task Sin_token_todo_responde_401(string ruta)
    {
        using var http = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(ruta)).StatusCode);
    }

    [Theory]
    [InlineData("/api/emisor")]
    [InlineData("/health")]
    [InlineData("/openapi/v1.json")]
    public async Task Lo_publico_responde_sin_token(string ruta)
    {
        using var http = api.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task El_administrador_inicial_entra_y_ve_sus_datos()
    {
        using var http = await api.ClienteConSesionAsync();

        var yo = await http.GetFromJsonAsync<JsonElement>("/api/auth/yo");

        Assert.Equal(ApiDePrueba.CorreoAdmin, yo.GetProperty("correo").GetString());
        Assert.Equal("Administrador", yo.GetProperty("rol").GetString());
    }

    [Fact]
    public async Task Una_clave_incorrecta_da_401_con_mensaje()
    {
        using var http = api.CreateClient();

        var r = await http.PostAsJsonAsync("/api/auth/ingresar", new { correo = ApiDePrueba.CorreoAdmin, clave = "no-es-la-clave" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("Correo o contraseña incorrectos.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Un_token_alterado_no_sirve()
    {
        var token = await api.TokenAsync(ApiDePrueba.CorreoAdmin, ApiDePrueba.ClaveAdmin);
        using var http = api.CreateClient();
        // Cambia el último carácter de la firma.
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token[..^1] + (token[^1] == 'A' ? 'B' : 'A'));

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/comprobantes")).StatusCode);
    }

    [Fact]
    public async Task Un_operador_emite_pero_no_gestiona_usuarios()
    {
        using var admin = await api.ClienteConSesionAsync();
        var (_, correo, clave) = await api.CrearUsuarioAsync(admin);
        using var operador = await api.ClienteConSesionAsync(correo, clave);

        Assert.Equal(HttpStatusCode.OK, (await operador.GetAsync("/api/comprobantes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operador.GetAsync("/api/usuarios")).StatusCode);
        var crear = await operador.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Intruso", correo = "intruso@prueba.pe", rol = "Administrador", clave = "clave-de-intruso-1" });
        Assert.Equal(HttpStatusCode.Forbidden, crear.StatusCode);
    }

    [Fact]
    public async Task Una_cuenta_de_consulta_lee_pero_no_emite_ni_cambia_nada()
    {
        using var admin = await api.ClienteConSesionAsync();
        var (_, correo, clave) = await api.CrearUsuarioAsync(admin, "Consulta");
        using var consulta = await api.ClienteConSesionAsync(correo, clave);

        Assert.Equal(HttpStatusCode.OK, (await consulta.GetAsync("/api/panel")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await consulta.GetAsync("/api/comprobantes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await consulta.GetAsync("/api/resumenes/por-informar")).StatusCode);
        var emitir = await consulta.PostAsJsonAsync("/api/comprobantes",
            new { serie = "F001", clienteId = 1, items = new[] { new { productoId = 1, cantidad = 1 } } });
        Assert.Equal(HttpStatusCode.Forbidden, emitir.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consulta.PostAsJsonAsync("/api/clientes", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consulta.PostAsync("/api/comprobantes/1/enviar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consulta.GetAsync("/api/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Desactivar_una_cuenta_corta_su_sesion_abierta_y_no_la_deja_volver()
    {
        using var admin = await api.ClienteConSesionAsync();
        var (id, correo, clave) = await api.CrearUsuarioAsync(admin);
        using var operador = await api.ClienteConSesionAsync(correo, clave);
        Assert.Equal(HttpStatusCode.OK, (await operador.GetAsync("/api/comprobantes")).StatusCode);

        (await admin.PutAsJsonAsync($"/api/usuarios/{id}/estado", new { activo = false })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await operador.GetAsync("/api/comprobantes")).StatusCode);
        using var http = api.CreateClient();
        var reingreso = await http.PostAsJsonAsync("/api/auth/ingresar", new { correo, clave });
        Assert.Equal(HttpStatusCode.Unauthorized, reingreso.StatusCode);
        Assert.Contains("desactivada", await reingreso.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cambiar_la_clave_invalida_los_tokens_anteriores_y_entrega_uno_nuevo()
    {
        using var admin = await api.ClienteConSesionAsync();
        var (_, correo, clave) = await api.CrearUsuarioAsync(admin);
        using var otroEquipo = await api.ClienteConSesionAsync(correo, clave);
        using var esteEquipo = await api.ClienteConSesionAsync(correo, clave);

        var r = await esteEquipo.PostAsJsonAsync("/api/auth/clave", new { claveActual = clave, claveNueva = "otra-clave-nueva-456" });
        r.EnsureSuccessStatusCode();
        var nuevo = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

        Assert.Equal(HttpStatusCode.Unauthorized, (await otroEquipo.GetAsync("/api/comprobantes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await esteEquipo.GetAsync("/api/comprobantes")).StatusCode);
        esteEquipo.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", nuevo);
        Assert.Equal(HttpStatusCode.OK, (await esteEquipo.GetAsync("/api/comprobantes")).StatusCode);
    }

    [Fact]
    public async Task Cinco_fallos_bloquean_la_cuenta_aunque_luego_se_use_la_clave_correcta()
    {
        using var admin = await api.ClienteConSesionAsync();
        var (_, correo, clave) = await api.CrearUsuarioAsync(admin);
        using var http = api.CreateClient();

        for (var i = 0; i < 5; i++)
            await http.PostAsJsonAsync("/api/auth/ingresar", new { correo, clave = $"equivocada-{i}" });
        var r = await http.PostAsJsonAsync("/api/auth/ingresar", new { correo, clave });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Contains("bloqueada", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task No_se_crea_un_usuario_con_clave_corta_ni_correo_repetido()
    {
        using var admin = await api.ClienteConSesionAsync();

        var corta = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "X", correo = "corta@prueba.pe", rol = "Operador", clave = "123" });
        var repetido = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "X", correo = ApiDePrueba.CorreoAdmin.ToUpperInvariant(), rol = "Operador", clave = "clave-larga-valida" });

        Assert.Equal(HttpStatusCode.BadRequest, corta.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, repetido.StatusCode);
        Assert.Contains("Ya existe", await repetido.Content.ReadAsStringAsync());
    }
}
