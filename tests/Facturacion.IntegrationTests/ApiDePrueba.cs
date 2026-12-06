using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Facturacion.IntegrationTests;

/// <summary>
/// La API completa (Program.cs real) sobre un PostgreSQL de verdad, levantado en Docker
/// una sola vez para todas las pruebas. Solo se reemplaza el cliente de SUNAT: las pruebas
/// no dependen de internet ni del servicio beta.
/// </summary>
public sealed class ApiDePrueba : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string CorreoAdmin = "admin@prueba.pe";
    public const string ClaveAdmin = "clave-admin-de-prueba";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public SunatFalsa Sunat { get; } = new();

    /// <summary>El tipo de cambio que "publica SUNAT" en las pruebas: S/ 3.478 por dólar, con la fecha de hoy.</summary>
    public TipoCambioFalso TipoCambio { get; } = new();

    /// <summary>
    /// Demora al firmar. Alarga a propósito el tiempo entre leer y guardar un comprobante, para que
    /// las pruebas de concurrencia choquen siempre y no solo cuando el azar lo quiera.
    /// </summary>
    public TimeSpan DemoraFirma { get; set; } = TimeSpan.Zero;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        // La primera consulta del ticket va enseguida: la SUNAT falsa responde al momento.
        DarDeBaja.EsperaPrimeraConsulta = TimeSpan.Zero;
        EnviarResumenDiario.EsperaPrimeraConsulta = TimeSpan.Zero;
        // Crear el cliente arranca la API: aplica migraciones, siembra datos y crea el administrador.
        CreateClient().Dispose();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Pruebas" para que no se lea appsettings.Development.json.
        builder.UseEnvironment("Pruebas");
        // UseSetting y no ConfigureAppConfiguration: Program.cs lee estos valores al registrar servicios.
        builder.UseSetting("ConnectionStrings:Facturacion", _postgres.GetConnectionString());
        builder.UseSetting("BaseDeDatos:MigrarAlIniciar", "true");
        builder.UseSetting("BaseDeDatos:SembrarDatosDemo", "true");
        builder.UseSetting("Autenticacion:ClaveJwt", "clave-jwt-solo-para-pruebas-de-integracion-0123456789");
        builder.UseSetting("Autenticacion:AdministradorInicial:Correo", CorreoAdmin);
        builder.UseSetting("Autenticacion:AdministradorInicial:Clave", ClaveAdmin);
        // Todas las pruebas ingresan desde la misma "dirección": se sube el límite por minuto.
        builder.UseSetting("Autenticacion:IngresosPorMinuto", "1000");
        // Las pruebas envían a mano; el proceso en segundo plano las volvería impredecibles.
        builder.UseSetting("Sunat:EnvioAutomatico", "false");

        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IClienteSunat>(Sunat);
            s.AddSingleton<IFuenteTipoCambio>(TipoCambio);
            s.AddSingleton<Facturacion.Infrastructure.Firma.FirmadorXml>();
            s.AddSingleton<IFirmadorXml>(sp => new FirmadorLento(
                sp.GetRequiredService<Facturacion.Infrastructure.Firma.FirmadorXml>(), () => DemoraFirma));
        });
    }

    /// <summary>Cliente HTTP con la sesión ya iniciada.</summary>
    public async Task<HttpClient> ClienteConSesionAsync(string correo = CorreoAdmin, string clave = ClaveAdmin)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(correo, clave));
        return http;
    }

    public async Task<string> TokenAsync(string correo, string clave)
    {
        using var http = CreateClient();
        var r = await http.PostAsJsonAsync("/api/auth/ingresar", new { correo, clave });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    /// <summary>Crea un usuario con un correo único y devuelve su id, correo y clave.</summary>
    public async Task<(int Id, string Correo, string Clave)> CrearUsuarioAsync(HttpClient admin, string rol = "Operador")
    {
        var correo = $"usuario-{Guid.NewGuid():N}@prueba.pe";
        const string clave = "clave-de-usuario-123";
        var r = await admin.PostAsJsonAsync("/api/usuarios", new { nombre = "Usuario de prueba", correo, rol, clave });
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        return (id, correo, clave);
    }
}

/// <summary>
/// Reemplaza al servicio de SUNAT. Cada prueba define qué responde; además cuenta los envíos
/// y puede demorar la respuesta para provocar envíos simultáneos.
/// </summary>
public sealed class SunatFalsa : IClienteSunat
{
    private int _envios;

    public Func<string, ResultadoEnvio> Responder { get; set; } = _ => ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1, 2, 3]);
    public TimeSpan Demora { get; set; } = TimeSpan.Zero;
    public ConcurrentBag<string> Archivos { get; } = [];
    /// <summary>Respuesta a la consulta de CDR; recibe el número consultado (F001-5). Por defecto, "no existe".</summary>
    public Func<string, ResultadoConsulta> ResponderConsulta { get; set; } = NoExiste;
    public ConcurrentBag<string> Consultas { get; } = [];

    // Código y texto de ejemplo: la prueba solo comprueba que se muestren tal cual.
    private static ResultadoConsulta NoExiste(string _) => new("0011", "El comprobante de pago electrónico no existe", null);
    public int Envios => _envios;

    public async Task<ResultadoEnvio> EnviarAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _envios);
        Archivos.Add(nombreArchivo);
        if (Demora > TimeSpan.Zero) await Task.Delay(Demora, ct);
        return Responder(nombreArchivo);
    }

    public Task<ResultadoConsulta> ConsultarCdrAsync(
        string ruc, TipoComprobante tipo, string serie, int correlativo, CancellationToken ct = default)
    {
        Consultas.Add($"{ruc}-{tipo.Codigo()}-{serie}-{correlativo}");
        return Task.FromResult(ResponderConsulta($"{serie}-{correlativo}"));
    }

    private int _tickets;
    private readonly ConcurrentDictionary<string, string> _archivoDelTicket = new();

    /// <summary>Archivos enviados con sendSummary (comunicaciones de baja).</summary>
    public ConcurrentBag<string> Resumenes { get; } = [];
    /// <summary>Respuesta a sendSummary; recibe el nombre del archivo. Por defecto, un ticket nuevo.</summary>
    public Func<string, ResultadoResumen>? ResponderResumen { get; set; }
    /// <summary>Respuesta a getStatus; recibe la comunicación (RA-AAAAMMDD-N). Por defecto, aceptada.</summary>
    public Func<string, ResultadoEnvio> ResponderTicket { get; set; } = BajaAceptada;

    public static ResultadoEnvio BajaAceptada(string ra) =>
        ResultadoEnvio.DesdeCdr("0", $"La Comunicacion de baja {ra}, ha sido aceptada", [], [4, 5, 6]) with { Referencia = ra };

    public Task<ResultadoResumen> EnviarResumenAsync(string nombreArchivo, string xmlFirmado, CancellationToken ct = default)
    {
        Resumenes.Add(nombreArchivo);
        if (ResponderResumen is { } responder) return Task.FromResult(responder(nombreArchivo));
        var ticket = $"T{Interlocked.Increment(ref _tickets)}";
        // 20000000001-RA-20261205-1 -> RA-20261205-1
        _archivoDelTicket[ticket] = nombreArchivo[(nombreArchivo.IndexOf('-') + 1)..];
        return Task.FromResult(new ResultadoResumen(ticket, null));
    }

    public Task<ResultadoEnvio> ConsultarTicketAsync(string ticket, CancellationToken ct = default) =>
        Task.FromResult(ResponderTicket(_archivoDelTicket.GetValueOrDefault(ticket, "?")));

    public void Reiniciar()
    {
        Resumenes.Clear();
        ResponderResumen = null;
        ResponderTicket = BajaAceptada;
        Consultas.Clear();
        ResponderConsulta = NoExiste;
        Interlocked.Exchange(ref _envios, 0);
        Archivos.Clear();
        Demora = TimeSpan.Zero;
        Responder = _ => ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1, 2, 3]);
    }
}

/// <summary>Firma con el firmador real, después de esperar la demora pedida.</summary>
internal sealed class FirmadorLento(IFirmadorXml real, Func<TimeSpan> demora) : IFirmadorXml
{
    public XmlFirmado Firmar(string xml)
    {
        if (demora() is { } d && d > TimeSpan.Zero) Thread.Sleep(d);
        return real.Firmar(xml);
    }
}

/// <summary>
/// Todas las clases de prueba comparten la misma API y base, y corren una tras otra
/// (dentro de cada prueba sí hay pedidos en paralelo cuando se prueba concurrencia).
/// </summary>
[CollectionDefinition(Nombre)]
public sealed class ColeccionApi : ICollectionFixture<ApiDePrueba>
{
    public const string Nombre = "API con PostgreSQL";
}

/// <summary>Fuente de tipo de cambio sin red: publica 3.474 / 3.478 con la fecha de hoy en Perú, o nada si no responde.</summary>
public sealed class TipoCambioFalso : IFuenteTipoCambio
{
    public bool Responde { get; set; } = true;
    public int Consultas { get; private set; }

    public Task<TipoCambio?> ConsultarAsync(CancellationToken ct = default)
    {
        Consultas++;
        var hoy = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Lima")).DateTime);
        return Task.FromResult(Responde ? Facturacion.Domain.TipoCambio.Crear(hoy, 3.474m, 3.478m, OrigenTipoCambio.Sunat) : null);
    }
}
