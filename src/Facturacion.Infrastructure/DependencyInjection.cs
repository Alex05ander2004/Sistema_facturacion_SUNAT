using System.Security.Cryptography.X509Certificates;
using Facturacion.Application;
using Facturacion.Infrastructure.Firma;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Persistencia;
using Facturacion.Infrastructure.Seguridad;
using Facturacion.Infrastructure.Sunat;
using Facturacion.Infrastructure.Ubl;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Facturacion.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFacturacion(this IServiceCollection services, IConfiguration config)
    {
        var conexion = config.GetConnectionString("Facturacion")
            ?? throw new InvalidOperationException("Falta la cadena de conexión 'Facturacion'.");

        services.AddDbContext<FacturacionDbContext>(o => o.UseNpgsql(conexion));
        services.AddScoped<IFacturacionDbContext>(sp => sp.GetRequiredService<FacturacionDbContext>());

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IReloj, RelojPeru>();
        services.AddSingleton<IGeneradorXml, GeneradorXmlUbl>();
        services.AddSingleton<IGeneradorXmlBaja, GeneradorXmlBaja>();
        services.AddSingleton(sp => CargarCertificado(config, sp.GetRequiredService<ILogger<FirmadorXml>>()));
        services.AddSingleton<IFirmadorXml, FirmadorXml>();
        services.AddSingleton<IGeneradorPdf, GeneradorPdf>();
        services.AddScoped<EmitirComprobante>();
        services.AddScoped<EmitirNotaCredito>();
        services.AddScoped<RegistrarCobro>();
        services.AddScoped<EmitirNotaDebito>();
        services.AddSingleton<IHasherClaves, HasherClaves>();
        services.AddScoped<Autenticacion>();

        services.Configure<OpcionesSunat>(config.GetSection("Sunat"));
        services.AddHttpClient<IClienteSunat, ClienteSunat>((sp, http) =>
            http.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<OpcionesSunat>>().Value.TimeoutSegundos));
        services.AddHttpClient<IFuenteTipoCambio, FuenteTipoCambioSunat>(http =>
        {
            http.BaseAddress = new Uri(FuenteTipoCambioSunat.Url);
            http.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<TiposDeCambio>();
        services.AddScoped<EnviarComprobante>();
        services.AddScoped<ConsultarCdr>();
        services.AddScoped<ProcesarBaja>();
        services.AddScoped<DarDeBaja>();
        services.AddScoped<ProcesarResumen>();
        services.AddScoped<EnviarResumenDiario>();
        services.AddHostedService<EnvioAutomatico>();
        return services;
    }

    private static X509Certificate2 CargarCertificado(IConfiguration config, ILogger logger)
    {
        var ruta = config["Certificado:Ruta"];
        if (string.IsNullOrWhiteSpace(ruta))
        {
            logger.LogWarning(
                "No se configuró Certificado:Ruta. Se usa un certificado autofirmado de prueba, válido solo para desarrollo.");
            return FirmadorXml.CrearCertificadoDePrueba(DatosDemo.RucDemo);
        }

        return X509CertificateLoader.LoadPkcs12FromFile(ruta, config["Certificado:Clave"],
            X509KeyStorageFlags.EphemeralKeySet);
    }
}

/// <summary>SUNAT trabaja con la fecha de Perú (UTC−5), no con la del servidor.</summary>
internal sealed class RelojPeru(TimeProvider tiempo) : IReloj
{
    private static readonly TimeZoneInfo ZonaPeru = TimeZoneInfo.FindSystemTimeZoneById("America/Lima");

    public DateOnly Hoy => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(tiempo.GetUtcNow(), ZonaPeru).DateTime);

    public DateTimeOffset Ahora => tiempo.GetUtcNow();
}
