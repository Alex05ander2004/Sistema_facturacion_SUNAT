using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Persistencia;
using Facturacion.Infrastructure.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Facturacion.UnitTests;

public class AutenticacionTests
{
    private const string Clave = "clave-de-prueba-123";

    private sealed class RelojFijo : IReloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);
        public DateOnly Hoy => DateOnly.FromDateTime(Ahora.DateTime);
    }

    /// <summary>Hasher trivial para que las pruebas no esperen el PBKDF2 real.</summary>
    private sealed class HasherFalso : IHasherClaves
    {
        public bool PedirRehash { get; set; }
        public string Hashear(string clave) => "h:" + clave;
        public bool Verificar(string hash, string clave, out bool debeRehashear)
        {
            debeRehashear = PedirRehash;
            return hash == "h:" + clave;
        }
    }

    private readonly RelojFijo _reloj = new();
    private readonly HasherFalso _hasher = new();
    private readonly FacturacionDbContext _db = new(new DbContextOptionsBuilder<FacturacionDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private Autenticacion Servicio() => new(_db, _hasher, _reloj);

    private async Task<Usuario> ConUsuario(string correo = "ana@demo.pe", RolUsuario rol = RolUsuario.Operador) =>
        await Servicio().CrearUsuarioAsync("Ana", correo, rol, Clave);

    [Fact]
    public async Task Ingresa_con_el_correo_en_cualquier_mayuscula_y_registra_la_fecha()
    {
        await ConUsuario();

        var r = await Servicio().IngresarAsync("  ANA@Demo.pe ", Clave);

        Assert.NotNull(r.Usuario);
        Assert.Equal(_reloj.Ahora, r.Usuario.UltimoIngreso);
    }

    [Fact]
    public async Task Correo_inexistente_y_clave_incorrecta_dan_el_mismo_mensaje()
    {
        await ConUsuario();

        var noExiste = await Servicio().IngresarAsync("nadie@demo.pe", Clave);
        var malaClave = await Servicio().IngresarAsync("ana@demo.pe", "otra-clave-cualquiera");

        Assert.Equal(Autenticacion.ErrorCredenciales, noExiste.Error);
        Assert.Equal(noExiste.Error, malaClave.Error);
    }

    [Fact]
    public async Task Cinco_fallos_bloquean_la_cuenta_quince_minutos_aun_con_la_clave_correcta()
    {
        await ConUsuario();
        for (var i = 0; i < Usuario.MaximoIntentosFallidos; i++)
            await Servicio().IngresarAsync("ana@demo.pe", "equivocada-" + i);

        var bloqueado = await Servicio().IngresarAsync("ana@demo.pe", Clave);
        Assert.Null(bloqueado.Usuario);
        Assert.Contains("bloqueada", bloqueado.Error);
        Assert.Contains("15 min", bloqueado.Error);

        _reloj.Ahora += Usuario.DuracionBloqueo;
        Assert.NotNull((await Servicio().IngresarAsync("ana@demo.pe", Clave)).Usuario);
    }

    [Fact]
    public async Task Un_ingreso_correcto_reinicia_el_contador_de_fallos()
    {
        await ConUsuario();
        for (var i = 0; i < Usuario.MaximoIntentosFallidos - 1; i++)
            await Servicio().IngresarAsync("ana@demo.pe", "equivocada");
        await Servicio().IngresarAsync("ana@demo.pe", Clave);
        await Servicio().IngresarAsync("ana@demo.pe", "equivocada");

        Assert.NotNull((await Servicio().IngresarAsync("ana@demo.pe", Clave)).Usuario);
    }

    [Fact]
    public async Task Una_cuenta_desactivada_no_entra_y_solo_lo_dice_con_la_clave_correcta()
    {
        var ana = await ConUsuario();
        var admin = await ConUsuario("admin@demo.pe", RolUsuario.Administrador);
        await Servicio().CambiarEstadoAsync(ana.Id, false, admin.Id);

        var conMalaClave = await Servicio().IngresarAsync("ana@demo.pe", "equivocada");
        var conBuenaClave = await Servicio().IngresarAsync("ana@demo.pe", Clave);

        Assert.Equal(Autenticacion.ErrorCredenciales, conMalaClave.Error);
        Assert.Contains("desactivada", conBuenaClave.Error);
    }

    [Fact]
    public async Task Cambiar_la_clave_o_desactivar_cambia_el_sello_y_cierra_sesiones()
    {
        var ana = await ConUsuario();
        var admin = await ConUsuario("admin@demo.pe", RolUsuario.Administrador);
        var sello = ana.SelloSeguridad;

        await Servicio().CambiarClaveAsync(ana.Id, Clave, "nueva-clave-segura-1");
        Assert.NotEqual(sello, ana.SelloSeguridad);

        sello = ana.SelloSeguridad;
        await Servicio().CambiarEstadoAsync(ana.Id, false, admin.Id);
        Assert.NotEqual(sello, ana.SelloSeguridad);
    }

    [Fact]
    public async Task Cambiar_la_clave_pide_la_actual_correcta()
    {
        var ana = await ConUsuario();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Servicio().CambiarClaveAsync(ana.Id, "no-es-la-actual", "nueva-clave-segura-1"));
        Assert.Contains("actual", ex.Message);
    }

    [Fact]
    public async Task Nadie_puede_desactivarse_a_si_mismo()
    {
        var admin = await ConUsuario("admin@demo.pe", RolUsuario.Administrador);

        await Assert.ThrowsAsync<DomainException>(() => Servicio().CambiarEstadoAsync(admin.Id, false, admin.Id));
    }

    [Fact]
    public async Task No_se_repiten_correos()
    {
        await ConUsuario();

        await Assert.ThrowsAsync<DomainException>(() => ConUsuario("ANA@demo.pe"));
    }

    [Fact]
    public async Task El_administrador_inicial_solo_se_crea_con_la_base_vacia()
    {
        Assert.True(await Servicio().CrearAdministradorInicialAsync("Admin", "admin@demo.pe", Clave));
        Assert.False(await Servicio().CrearAdministradorInicialAsync("Otro", "otro@demo.pe", Clave));

        var unico = Assert.Single(_db.Usuarios);
        Assert.Equal(RolUsuario.Administrador, unico.Rol);
    }

    [Fact]
    public async Task Si_el_hash_es_viejo_se_recalcula_al_entrar_sin_cerrar_sesiones()
    {
        var ana = await ConUsuario();
        var sello = ana.SelloSeguridad;
        _hasher.PedirRehash = true;

        await Servicio().IngresarAsync("ana@demo.pe", Clave);

        Assert.Equal(sello, ana.SelloSeguridad);
    }

    [Theory]
    [InlineData("corta")]
    [InlineData("aaaaaaaaaaaa")]
    public void Rechaza_claves_cortas_o_repetitivas(string clave)
    {
        Assert.Throws<DomainException>(() => Usuario.ValidarClave(clave));
    }

    [Theory]
    [InlineData("sin-arroba.pe")]
    [InlineData("dos@@demo.pe")]
    [InlineData("")]
    public void Rechaza_correos_invalidos(string correo)
    {
        Assert.Throws<DomainException>(() => Usuario.NormalizarCorreo(correo));
    }

    [Fact]
    public void El_hasher_real_usa_sal_y_verifica()
    {
        var hasher = new HasherClaves();
        var h1 = hasher.Hashear(Clave);
        var h2 = hasher.Hashear(Clave);

        Assert.NotEqual(h1, h2);
        Assert.DoesNotContain(Clave, h1);
        Assert.True(hasher.Verificar(h1, Clave, out _));
        Assert.False(hasher.Verificar(h1, "otra", out _));
    }
}
