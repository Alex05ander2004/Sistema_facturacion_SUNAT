using Facturacion.Api;
using Facturacion.Infrastructure;
using Facturacion.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFacturacion(builder.Configuration);
builder.Services.AddSesiones(builder.Configuration);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "Facturación electrónica SUNAT";
    doc.Info.Description = "Emisión de facturas y boletas con XML UBL 2.1 firmado. Datos de prueba ficticios.";
    return Task.CompletedTask;
}));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ManejadorReglasDeNegocio>();
builder.Services.AddHealthChecks().AddDbContextCheck<FacturacionDbContext>();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Documentación y chequeo de salud quedan abiertos; todo lo demás pide sesión.
app.MapOpenApi().AllowAnonymous();
app.MapScalarApiReference(o => o.WithTitle("Facturación electrónica")).AllowAnonymous();
app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription().AllowAnonymous();
app.MapHealthChecks("/health").AllowAnonymous();

app.MapSesiones();
app.MapCatalogos();
app.MapComprobantes();
app.MapBajas();
app.MapResumenes();
app.MapPanel();

if (app.Configuration.GetValue("BaseDeDatos:MigrarAlIniciar", false))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FacturacionDbContext>();
    await db.Database.MigrateAsync();
    if (app.Configuration.GetValue("BaseDeDatos:SembrarDatosDemo", false))
        await DatosDemo.SembrarAsync(db);
}

await app.CrearAdministradorInicialAsync();

// Para la demostración en Docker: la lista de comprobantes no empieza vacía.
if (app.Configuration.GetValue("BaseDeDatos:SembrarComprobantesDemo", false))
    await DatosDemo.SembrarComprobantesAsync(app.Services);

app.Run();

// Necesario para las pruebas de integración con WebApplicationFactory.
public partial class Program;
