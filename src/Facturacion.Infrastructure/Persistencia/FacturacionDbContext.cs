using Facturacion.Application;
using Facturacion.Domain;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.Infrastructure.Persistencia;

public sealed class FacturacionDbContext(DbContextOptions<FacturacionDbContext> options)
    : DbContext(options), IFacturacionDbContext
{
    public DbSet<Emisor> Emisores => Set<Emisor>();
    public DbSet<Cliente> Clientes => Set<Cliente>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Serie> Series => Set<Serie>();
    public DbSet<Comprobante> Comprobantes => Set<Comprobante>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<ComunicacionBaja> Bajas => Set<ComunicacionBaja>();
    public DbSet<ResumenDiario> Resumenes => Set<ResumenDiario>();
    public DbSet<TipoCambio> TiposCambio => Set<TipoCambio>();

    public async Task<T> ConSerieBloqueadaAsync<T>(
        string codigoSerie, Func<Serie, Task<T>> operacion, CancellationToken ct = default)
    {
        await using var transaccion = await Database.BeginTransactionAsync(ct);

        // FOR UPDATE bloquea la fila hasta el commit: las emisiones de la misma serie se ponen en fila.
        var serie = await Series
            .FromSql($"SELECT *, xmin FROM series WHERE \"Codigo\" = {codigoSerie} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new DomainException($"La serie {codigoSerie} no existe.");

        var resultado = await operacion(serie);
        await transaccion.CommitAsync(ct);
        return resultado;
    }

    public async Task<T> ConComprobanteBloqueadoAsync<T>(
        int id, Func<Comprobante, Task<T>> operacion, CancellationToken ct = default)
    {
        await using var transaccion = await Database.BeginTransactionAsync(ct);

        // Primero se bloquea la fila; luego se carga el comprobante (con sus líneas) ya bloqueado.
        await Database.ExecuteSqlAsync($"SELECT 1 FROM comprobantes WHERE \"Id\" = {id} FOR UPDATE", ct);
        var comprobante = await Comprobantes.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new DomainException($"El comprobante {id} no existe.");

        var resultado = await operacion(comprobante);
        await transaccion.CommitAsync(ct);
        return resultado;
    }

    public async Task BloquearComprobanteAsync(int id, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("El bloqueo de un comprobante solo dura dentro de una transacción.");
        await Database.ExecuteSqlAsync($"SELECT 1 FROM comprobantes WHERE \"Id\" = {id} FOR UPDATE", ct);
    }

    public async Task BloquearBajasDelDiaAsync(DateOnly fecha, MedioBaja medio, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("El bloqueo de la numeración de bajas solo dura dentro de una transacción.");
        // Bloqueo consultivo de PostgreSQL, propio de esa fecha: se libera solo al terminar la transacción.
        long clave = ClaveBloqueoBajas + (long)medio * 10_000_000 + fecha.DayNumber;
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({clave})", ct);
    }

    public async Task<T> EnTransaccionAsync<T>(Func<Task<T>> operacion, CancellationToken ct = default)
    {
        await using var transaccion = await Database.BeginTransactionAsync(ct);
        var resultado = await operacion();
        await transaccion.CommitAsync(ct);
        return resultado;
    }

    public async Task BloquearResumenAsync(int id, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("El bloqueo de un resumen solo dura dentro de una transacción.");
        await Database.ExecuteSqlAsync($"SELECT 1 FROM resumenes_diarios WHERE \"Id\" = {id} FOR UPDATE", ct);
    }

    /// <summary>Separa estas claves de bloqueo de cualquier otra que se use en la base.</summary>
    private const long ClaveBloqueoBajas = 0x5241_0000_0000; // "RA"

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Correo).HasMaxLength(200);
            e.HasIndex(x => x.Correo).IsUnique();
            e.Property(x => x.HashClave).HasMaxLength(200);
            e.Property(x => x.Rol).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<Emisor>(e =>
        {
            e.ToTable("emisores");
            e.Property(x => x.Ruc).HasMaxLength(11).IsFixedLength();
            e.Property(x => x.Ubigeo).HasMaxLength(6).IsFixedLength();
            e.Property(x => x.CuentaDetracciones).HasMaxLength(25);
            e.Property(x => x.EnvioBoletas).HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(ModoEnvioBoletas.Individual).HasSentinel(ModoEnvioBoletas.Individual);
        });

        b.Entity<Cliente>(e =>
        {
            e.ToTable("clientes");
            e.Property(x => x.NumeroDocumento).HasMaxLength(15);
            e.Property(x => x.RazonSocial).HasMaxLength(200);
            e.HasIndex(x => new { x.TipoDocumento, x.NumeroDocumento })
                .IsUnique()
                .HasFilter($"\"{nameof(Cliente.TipoDocumento)}\" <> {(int)TipoDocumentoIdentidad.SinDocumento}");
        });

        b.Entity<Producto>(e =>
        {
            e.ToTable("productos");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.UnidadMedida).HasMaxLength(3);
            e.Property(x => x.ValorUnitario).HasPrecision(12, 4);
            e.Property(x => x.Moneda).HasMaxLength(3).IsFixedLength().HasDefaultValue(Monedas.Soles);
            e.Property(x => x.Afectacion).HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(Afectacion.Gravado).HasSentinel(Afectacion.Gravado);
            e.Ignore(x => x.PrecioUnitario);
        });

        b.Entity<Serie>(e =>
        {
            e.ToTable("series");
            e.Property(x => x.Codigo).HasMaxLength(4).IsFixedLength();
            e.HasIndex(x => x.Codigo).IsUnique();
            // Mapea Version a la columna de sistema xmin: concurrencia optimista sin columna extra.
            e.Property(x => x.Version).IsRowVersion();
        });

        b.Entity<Comprobante>(e =>
        {
            e.ToTable("comprobantes");
            e.Property(x => x.Serie).HasMaxLength(4).IsFixedLength();
            e.Property(x => x.Moneda).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ClienteNumeroDocumento).HasMaxLength(15);
            e.Property(x => x.ClienteRazonSocial).HasMaxLength(200);
            foreach (var monto in new[] { nameof(Comprobante.TotalGravado), nameof(Comprobante.TotalIgv), nameof(Comprobante.Total) })
                e.Property(monto).HasPrecision(12, 2);
            // Segunda defensa: aunque fallara el control de concurrencia, la base no acepta números repetidos.
            e.HasIndex(x => new { x.Serie, x.Correlativo }).IsUnique();
            e.Ignore(x => x.Numero);
            e.Ignore(x => x.EstaVigente);
            e.Property(x => x.CodigoRespuestaSunat).HasMaxLength(10);
            e.Property(x => x.DescripcionRespuestaSunat).HasMaxLength(1000);
            // Para que el envío automático encuentre rápido lo pendiente.
            e.HasIndex(x => new { x.Estado, x.ProximoIntento });

            // Nota de crédito: el comprobante que modifica. Restrict: un comprobante con notas no se borra.
            e.HasOne<Comprobante>().WithMany().HasForeignKey(x => x.ReferenciaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ReferenciaNumero).HasMaxLength(13);
            e.Property(x => x.MotivoNota).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.MotivoDebito).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.TotalExonerado).HasPrecision(12, 2);
            e.Property(x => x.TotalInafecto).HasPrecision(12, 2);
            e.Property(x => x.TotalGratuito).HasPrecision(12, 2);
            e.Ignore(x => x.IgvGratuito);
            e.Ignore(x => x.EsGratuito);
            e.Property(x => x.DetraccionCodigo).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.DetraccionPorcentaje).HasPrecision(5, 2);
            e.Property(x => x.DetraccionMonto).HasPrecision(12, 2);
            e.Property(x => x.TipoCambio).HasPrecision(6, 3);
            e.Ignore(x => x.DetraccionEnMoneda);
            e.Property(x => x.DetraccionCuenta).HasMaxLength(25);
            e.Property(x => x.FormaPago).HasConversion<string>().HasMaxLength(10)
                .HasDefaultValue(FormaPago.Contado).HasSentinel(FormaPago.Contado);
            e.Ignore(x => x.MontoPendiente);
            e.Property(x => x.SustentoNota).HasMaxLength(Comprobante.LargoMaximoSustento);
            e.Ignore(x => x.PorInformarEnResumen);
            // Para que el envío automático encuentre las boletas por informar en el resumen diario.
            e.HasIndex(x => new { x.PorResumen, x.Estado, x.FechaEmision });

            e.OwnsMany(x => x.Lineas, l =>
            {
                l.ToTable("comprobante_lineas");
                l.WithOwner().HasForeignKey("ComprobanteId");
                l.HasKey(x => x.Id);
                l.Property(x => x.Cantidad).HasPrecision(12, 4);
                l.Property(x => x.ValorUnitario).HasPrecision(12, 4);
                l.Property(x => x.PrecioUnitario).HasPrecision(12, 2);
                l.Property(x => x.ValorVenta).HasPrecision(12, 2);
                l.Property(x => x.Igv).HasPrecision(12, 2);
                l.Ignore(x => x.CodigoAfectacion);
                l.Ignore(x => x.Importe);
                // Se guarda el código del catálogo 07 (10, 30). La migración marca como gravadas las líneas anteriores.
            });
            e.Navigation(x => x.Lineas).HasField("_lineas");

            e.OwnsMany(x => x.Cuotas, q =>
            {
                q.ToTable("comprobante_cuotas");
                q.WithOwner().HasForeignKey("ComprobanteId");
                q.HasKey(x => x.Id);
                q.Property(x => x.Monto).HasPrecision(12, 2);
                q.Ignore(x => x.Cobrada);
                q.Ignore(x => x.Identificador);
            });
            e.Navigation(x => x.Cuotas).HasField("_cuotas");
        });

        b.Entity<ComunicacionBaja>(e =>
        {
            e.ToTable("comunicaciones_baja");
            // El identificador RA-AAAAMMDD-N (o RC-...) no se repite: la base lo garantiza aunque fallara el bloqueo.
            e.Property(x => x.Medio).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Medio, x.Fecha, x.Correlativo }).IsUnique();
            e.HasOne<Comprobante>().WithMany().HasForeignKey(x => x.ComprobanteId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ComprobanteId);
            e.Property(x => x.ComprobanteTipo);
            e.Property(x => x.ComprobanteSerie).HasMaxLength(4).IsFixedLength();
            e.Property(x => x.Motivo).HasMaxLength(ComunicacionBaja.LargoMaximoMotivo);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Ticket).HasMaxLength(50);
            e.Property(x => x.CodigoRespuesta).HasMaxLength(10);
            e.Property(x => x.DescripcionRespuesta).HasMaxLength(1000);
            e.HasIndex(x => new { x.Estado, x.ProximoIntento });
            e.Ignore(x => x.Identificador);
            e.Ignore(x => x.ComprobanteNumero);
            e.Ignore(x => x.EnCurso);
        });

        b.Entity<TipoCambio>(e =>
        {
            e.ToTable("tipos_cambio");
            e.HasKey(x => x.Fecha);
            e.Property(x => x.Compra).HasPrecision(6, 3);
            e.Property(x => x.Venta).HasPrecision(6, 3);
            e.Property(x => x.Origen).HasConversion<string>().HasMaxLength(10);
        });

        b.Entity<ResumenDiario>(e =>
        {
            e.ToTable("resumenes_diarios");
            // RC-AAAAMMDD-N no se repite entre resúmenes; con los resúmenes de baja lo cuida el bloqueo del día.
            e.HasIndex(x => new { x.Fecha, x.Correlativo }).IsUnique();
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Ticket).HasMaxLength(50);
            e.Property(x => x.CodigoRespuesta).HasMaxLength(10);
            e.Property(x => x.DescripcionRespuesta).HasMaxLength(1000);
            e.HasIndex(x => new { x.Estado, x.ProximoIntento });
            e.Ignore(x => x.Identificador);
            e.Ignore(x => x.EnCurso);

            e.OwnsMany(x => x.Lineas, l =>
            {
                l.ToTable("resumen_diario_lineas");
                l.WithOwner().HasForeignKey("ResumenId");
                l.HasKey(x => x.Id);
                l.HasOne<Comprobante>().WithMany().HasForeignKey(x => x.ComprobanteId).OnDelete(DeleteBehavior.Restrict);
                l.HasIndex(x => x.ComprobanteId);
                l.Property(x => x.ComprobanteSerie).HasMaxLength(4).IsFixedLength();
                l.Property(x => x.Moneda).HasMaxLength(3).IsFixedLength();
                l.Property(x => x.Total).HasPrecision(12, 2);
                l.Ignore(x => x.ComprobanteNumero);
            });
            e.Navigation(x => x.Lineas).HasField("_lineas");
        });
    }
}
