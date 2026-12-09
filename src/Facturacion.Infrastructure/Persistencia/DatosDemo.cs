using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Facturacion.Infrastructure.Persistencia;

/// <summary>
/// Datos ficticios para probar el sistema. El RUC 20000000001 no pertenece a ninguna empresa real.
/// </summary>
public static class DatosDemo
{
    public const string RucDemo = "20000000001";

    public static async Task SembrarAsync(FacturacionDbContext db, CancellationToken ct = default)
    {
        if (await db.Emisores.AnyAsync(ct)) return;

        var emisor = new Emisor
        {
            Ruc = RucDemo,
            RazonSocial = "EMPRESA DEMO S.A.C.",
            NombreComercial = "DEMO",
            Ubigeo = "040101",
            Departamento = "AREQUIPA",
            Provincia = "AREQUIPA",
            Distrito = "AREQUIPA",
            Direccion = "CALLE FICTICIA 123",
        };
        // Cuenta ficticia: solo para que la demostración pueda emitir facturas con detracción.
        emisor.CambiarCuentaDetracciones("00-000-123456");
        db.Emisores.Add(emisor);

        db.Series.AddRange(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Serie.Crear(TipoComprobante.Boleta, "B001"),
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"),
            Serie.Crear(TipoComprobante.NotaCredito, "BC01"),
            Serie.Crear(TipoComprobante.NotaDebito, "FD01"),
            Serie.Crear(TipoComprobante.NotaDebito, "BD01"));

        db.Productos.AddRange(
            Producto.Crear("CAF-001", "Café americano", Catalogos.UnidadBienes, 6.7797m),
            Producto.Crear("SAN-001", "Sándwich de pollo", Catalogos.UnidadBienes, 11.0169m),
            Producto.Crear("SRV-001", "Servicio de catering por hora", Catalogos.UnidadServicios, 84.7458m),
            Producto.Crear("LIC-001", "Licencia anual de software", Catalogos.UnidadServicios, 84.7458m, Monedas.Dolares),
            Producto.Crear("LIB-001", "Libro de cocina arequipeña", Catalogos.UnidadBienes, 45m, afectacion: Afectacion.Exonerado),
            Producto.Crear("EDU-001", "Taller de barismo (centro educativo)", Catalogos.UnidadServicios, 120m, afectacion: Afectacion.Inafecto));

        db.Clientes.AddRange(
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE DEMO E.I.R.L.", "AV. EJEMPLO 456, AREQUIPA"),
            Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE DE PRUEBA", null),
            Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "", "CLIENTES VARIOS", null));

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Una semana de comprobantes de muestra para que la demostración y su panel no empiecen vacíos: facturas, boletas, una venta en dólares
    /// y operaciones exoneradas e inafectas. Se emiten como cualquier otro (número, XML y firma) y quedan pendientes:
    /// el envío automático los manda al servicio beta de SUNAT en cuanto arranca. Solo si aún no hay comprobantes.
    /// </summary>
    /// <summary>Cuenta de solo consulta que usa n8n en la demostración. Como la del administrador, es pública: solo para probar.</summary>
    public const string CorreoConsulta = "n8n@demo.pe";
    public const string ClaveConsulta = "solo-lectura-2026";

    public static async Task SembrarComprobantesAsync(IServiceProvider servicios, CancellationToken ct = default)
    {
        using var scope = servicios.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FacturacionDbContext>();

        // Cuenta de solo consulta para la automatización con n8n (perfil "automatizacion" del docker-compose).
        if (!await db.Usuarios.AnyAsync(u => u.Correo == CorreoConsulta, ct))
            await scope.ServiceProvider.GetRequiredService<Autenticacion>()
                .CrearUsuarioAsync("n8n (solo consulta)", CorreoConsulta, RolUsuario.Consulta, ClaveConsulta, ct);

        if (await db.Comprobantes.AnyAsync(ct)) return;

        var productos = await db.Productos.ToDictionaryAsync(p => p.Codigo, p => p.Id, ct);
        // El primer cliente de cada tipo de documento: los de la siembra.
        var clientes = (await db.Clientes.OrderBy(c => c.Id).ToListAsync(ct))
            .GroupBy(c => c.TipoDocumento).ToDictionary(g => g.Key, g => g.First().Id);
        var hoy = scope.ServiceProvider.GetRequiredService<IReloj>().Hoy;

        // Tipos de cambio de la semana pasada, para las ventas en dólares de esos días. El de hoy se consulta a SUNAT.
        for (var dias = 7; dias >= 1; dias--)
        {
            var fecha = hoy.AddDays(-dias);
            if (!await db.TiposCambio.AnyAsync(t => t.Fecha == fecha, ct))
                db.TiposCambio.Add(TipoCambio.Crear(fecha, 3.468m + dias * 0.002m, 3.474m + dias * 0.002m, OrigenTipoCambio.Manual));
        }
        await db.SaveChangesAsync(ct);

        EmitirComprobanteSolicitud Venta(string serie, TipoDocumentoIdentidad cliente, params (string Codigo, decimal Cantidad)[] items) =>
            new(serie, clientes[cliente], items.Select(i => new ItemSolicitud(productos[i.Codigo], i.Cantidad)).ToList());

        // Agrega productos entregados gratis, como bonificación.
        EmitirComprobanteSolicitud ConRegalo(EmitirComprobanteSolicitud venta, params (string Codigo, decimal Cantidad)[] regalos) =>
            venta with { Items = [.. venta.Items, .. regalos.Select(r => new ItemSolicitud(productos[r.Codigo], r.Cantidad, Gratuita: true))] };

        // Una semana de ventas, de la más antigua a hoy, para que el panel tenga historia desde el primer arranque.
        var semana = new (int DiasAtras, EmitirComprobanteSolicitud Venta)[]
        {
            // Al crédito, una cuota que venció ayer y sigue sin cobrar: aparece como vencida en el panel.
            (6, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 2m), ("CAF-001", 6m))
                with { Cuotas = [new(248.00m, hoy.AddDays(-1))] }),
            (6, Venta("B001", TipoDocumentoIdentidad.SinDocumento, ("CAF-001", 3m))),
            (5, Venta("B001", TipoDocumentoIdentidad.Dni, ("EDU-001", 1m), ("LIB-001", 2m))),
            // Al crédito en dos cuotas, a 15 y 45 días.
            (4, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 4m), ("SAN-001", 20m))
                with { Cuotas = [new(330.00m, hoy.AddDays(11)), new(330.00m, hoy.AddDays(41))] }),
            (4, Venta("B001", TipoDocumentoIdentidad.SinDocumento, ("SAN-001", 2m), ("CAF-001", 2m))),
            (3, Venta("F001", TipoDocumentoIdentidad.Ruc, ("CAF-001", 30m))),
            // US$ 100.00 sin documento: al tipo de cambio del día no llega a S/ 700.
            (3, Venta("B001", TipoDocumentoIdentidad.SinDocumento, ("LIC-001", 1m))),
            // US$ 300.00 en licencias: pasa de S/ 700 al tipo de cambio, así que la detracción se calcula en soles.
            (2, Venta("F001", TipoDocumentoIdentidad.Ruc, ("LIC-001", 3m)) with { Detraccion = "037" }),
            (2, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 1m), ("SAN-001", 6m))),
            (2, Venta("B001", TipoDocumentoIdentidad.Dni, ("LIB-001", 1m))),
            // Un libro de regalo, sin nada cobrado: la boleta suma cero y lleva la leyenda de transferencia gratuita.
            (2, ConRegalo(Venta("B001", TipoDocumentoIdentidad.Dni), ("LIB-001", 1m))),
            // Con la compra, dos cafés (gravados) y un taller (inafecto) de bonificación.
            (1, ConRegalo(Venta("F001", TipoDocumentoIdentidad.Ruc, ("SAN-001", 10m)), ("CAF-001", 2m), ("EDU-001", 1m))),
            // S/ 815.00 en servicios: sujeta a detracción del 12 % (demás servicios gravados con el IGV).
            // Con detracción y al crédito: las dos cuotas suman el total menos la detracción (815.00 - 97.80).
            (1, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 5m), ("CAF-001", 15m), ("SAN-001", 15m))
                with { Detraccion = "037", Cuotas = [new(358.60m, hoy.AddDays(29)), new(358.60m, hoy.AddDays(59))] }),
            (0, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 3m), ("CAF-001", 12m), ("SAN-001", 12m))),
            (0, Venta("B001", TipoDocumentoIdentidad.SinDocumento, ("CAF-001", 2m), ("SAN-001", 1m))),
            (0, Venta("F001", TipoDocumentoIdentidad.Ruc, ("LIC-001", 1m))),
            (0, Venta("B001", TipoDocumentoIdentidad.Dni, ("LIB-001", 1m), ("EDU-001", 1m), ("CAF-001", 1m))),
            (0, Venta("F001", TipoDocumentoIdentidad.Ruc, ("SRV-001", 1m))),
        };
        foreach (var (diasAtras, venta) in semana)
        {
            var emitir = ActivatorUtilities.CreateInstance<EmitirComprobante>(scope.ServiceProvider, new RelojFijo(hoy.AddDays(-diasAtras)));
            await emitir.EjecutarAsync(venta, ct);
        }
    }

    /// <summary>Reloj que marca un día fijo: la siembra emite con fecha de días anteriores.</summary>
    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly Hoy => hoy;
        public DateTimeOffset Ahora => DateTimeOffset.UtcNow;
    }
}
