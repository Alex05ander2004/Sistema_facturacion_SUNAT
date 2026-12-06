using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Sunat;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Facturacion.UnitTests;

public class EnvioSunatTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

    private static Comprobante Factura() => Comprobante.Emitir(
        Serie.Crear(TipoComprobante.Factura, "F001"),
        Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null),
        new DateOnly(2026, 12, 4),
        [(Producto.Crear("P1", "Producto", "NIU", 10m), 1m)]);

    /// <summary>Arma un CDR como los que devuelve SUNAT: un ZIP con R-....xml (ApplicationResponse).</summary>
    private static byte[] Cdr(string codigo, string descripcion, params string[] notas)
    {
        XNamespace ar = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var xml = new XElement(ar + "ApplicationResponse",
            notas.Select(n => new XElement(cbc + "Note", n)),
            new XElement(cac + "DocumentResponse",
                new XElement(cac + "Response",
                    new XElement(cbc + "ReferenceID", "F001-1"),
                    new XElement(cbc + "ResponseCode", codigo),
                    new XElement(cbc + "Description", descripcion))));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("dummy/");
            using var w = new StreamWriter(zip.CreateEntry("R-20000000001-01-F001-1.xml").Open());
            w.Write(xml.ToString());
        }
        return ms.ToArray();
    }

    private static string RespuestaConCdr(byte[] cdr) =>
        $"""
        <soap-env:Envelope xmlns:soap-env="http://schemas.xmlsoap.org/soap/envelope/"><soap-env:Body>
        <br:sendBillResponse xmlns:br="http://service.sunat.gob.pe"><applicationResponse>{Convert.ToBase64String(cdr)}</applicationResponse></br:sendBillResponse>
        </soap-env:Body></soap-env:Envelope>
        """;

    private static string Falla(string faultcode, string faultstring) =>
        $"""
        <soap-env:Envelope xmlns:soap-env="http://schemas.xmlsoap.org/soap/envelope/"><soap-env:Body>
        <soap-env:Fault><faultcode>{faultcode}</faultcode><faultstring>{faultstring}</faultstring></soap-env:Fault>
        </soap-env:Body></soap-env:Envelope>
        """;

    [Fact]
    public void Lee_el_cdr_aceptado_con_sus_observaciones()
    {
        var cdr = Cdr("0", "La Factura numero F001-1, ha sido aceptada", "4252 - El dato ingresado no cumple con el formato");

        var r = ClienteSunat.Interpretar(RespuestaConCdr(cdr))!;

        Assert.Equal(TipoResultadoEnvio.Aceptado, r.Tipo);
        Assert.Equal("0", r.Codigo);
        Assert.Equal("La Factura numero F001-1, ha sido aceptada", r.Descripcion);
        Assert.Equal(["4252 - El dato ingresado no cumple con el formato"], r.Observaciones);
        Assert.Equal(cdr, r.Cdr);
    }

    [Fact]
    public void Un_cdr_con_codigo_2000_a_3999_es_un_rechazo()
    {
        var r = ClienteSunat.Interpretar(RespuestaConCdr(Cdr("2800", "El dato ingresado en el tipo de documento no es valido")))!;

        Assert.Equal(TipoResultadoEnvio.Rechazado, r.Tipo);
        Assert.NotNull(r.Cdr);
    }

    [Theory]
    [InlineData("soap-env:Client.0109", "El sistema no puede responder su solicitud", TipoResultadoEnvio.FalloTemporal, "0109")]
    [InlineData("soap-env:Client.1033", "El comprobante fue registrado previamente con otros datos", TipoResultadoEnvio.Error, "1033")]
    [InlineData("soap-env:Client.2335", "El documento electronico ingresado ha sido alterado", TipoResultadoEnvio.Rechazado, "2335")]
    [InlineData("soap-env:Server", "0130", TipoResultadoEnvio.FalloTemporal, "0130")]
    [InlineData("soap-env:Server", "Internal error", TipoResultadoEnvio.FalloTemporal, null)]
    public void Clasifica_las_fallas_soap_por_su_codigo(string faultcode, string faultstring, TipoResultadoEnvio tipo, string? codigo)
    {
        var r = ClienteSunat.Interpretar(Falla(faultcode, faultstring))!;

        Assert.Equal(tipo, r.Tipo);
        Assert.Equal(codigo, r.Codigo);
        Assert.Null(r.Cdr);
    }

    [Fact]
    public void Una_respuesta_sin_cdr_ni_falla_no_se_reconoce()
    {
        Assert.Null(ClienteSunat.Interpretar("<html><body>Bad gateway</body></html>"));
        Assert.Null(ClienteSunat.Interpretar(""));
        // Página de error del beta que ni siquiera es XML válido.
        Assert.Null(ClienteSunat.Interpretar("<!DOCTYPE html><html><body><p>401 Unauthorized<br></body></html>"));
    }

    [Fact]
    public async Task Envia_el_zip_con_el_xml_y_las_credenciales_sol()
    {
        string? cuerpo = null;
        string? accion = null;
        var http = new HttpClient(new ManejadorFalso(async req =>
        {
            cuerpo = await req.Content!.ReadAsStringAsync();
            accion = req.Headers.GetValues("SOAPAction").Single();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(RespuestaConCdr(Cdr("0", "Aceptada"))) };
        }));
        var cliente = new ClienteSunat(http,
            Options.Create(new OpcionesSunat { Usuario = "20000000001MODDATOS", Clave = "moddatos" }),
            NullLogger<ClienteSunat>.Instance);

        var r = await cliente.EnviarAsync("20000000001-01-F001-1", "<Invoice>hola</Invoice>");

        Assert.Equal(TipoResultadoEnvio.Aceptado, r.Tipo);
        Assert.Equal("urn:sendBill", accion);
        var sobre = XDocument.Parse(cuerpo!);
        Assert.Equal("20000000001MODDATOS", sobre.Descendants().Single(e => e.Name.LocalName == "Username").Value);
        Assert.Equal("20000000001-01-F001-1.zip", sobre.Descendants("fileName").Single().Value);

        using var zip = new ZipArchive(new MemoryStream(Convert.FromBase64String(sobre.Descendants("contentFile").Single().Value)));
        var entrada = Assert.Single(zip.Entries);
        Assert.Equal("20000000001-01-F001-1.xml", entrada.FullName);
        using var lector = new StreamReader(entrada.Open(), Encoding.UTF8);
        Assert.Equal("<Invoice>hola</Invoice>", lector.ReadToEnd());
    }

    [Fact]
    public async Task Si_no_hay_red_devuelve_un_fallo_temporal_sin_lanzar()
    {
        var http = new HttpClient(new ManejadorFalso(_ => Task.FromException<HttpResponseMessage>(new HttpRequestException("No se puede conectar"))));
        var cliente = new ClienteSunat(http, Options.Create(new OpcionesSunat()), NullLogger<ClienteSunat>.Instance);

        var r = await cliente.EnviarAsync("x", "<a/>");

        Assert.Equal(TipoResultadoEnvio.FalloTemporal, r.Tipo);
    }

    [Fact]
    public void Aceptado_guarda_el_cdr_y_ya_no_se_puede_reenviar()
    {
        var c = Factura();

        c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", ["4252 - obs"], [1, 2, 3]), Ahora);

        Assert.Equal(EstadoSunat.Aceptado, c.Estado);
        Assert.Equal("4252 - obs", c.ObservacionesSunat);
        Assert.Equal([1, 2, 3], c.Cdr);
        Assert.Equal(1, c.IntentosEnvio);
        Assert.Throws<DomainException>(() => c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "", [], []), Ahora));
    }

    [Fact]
    public void Un_fallo_temporal_lo_deja_pendiente_con_espera_creciente()
    {
        var c = Factura();

        c.RegistrarEnvio(ResultadoEnvio.SinRespuesta("timeout"), Ahora);
        Assert.Equal(EstadoSunat.Pendiente, c.Estado);
        Assert.Equal(Ahora.AddMinutes(1), c.ProximoIntento);

        c.RegistrarEnvio(ResultadoEnvio.SinRespuesta("timeout"), Ahora);
        c.RegistrarEnvio(ResultadoEnvio.SinRespuesta("timeout"), Ahora);
        Assert.Equal(Ahora.AddMinutes(4), c.ProximoIntento);
    }

    [Fact]
    public void Tras_el_maximo_de_intentos_pasa_a_error()
    {
        var c = Factura();

        for (var i = 0; i < Comprobante.MaximoIntentos; i++)
            c.RegistrarEnvio(ResultadoEnvio.SinRespuesta("timeout"), Ahora);

        Assert.Equal(EstadoSunat.Error, c.Estado);
        Assert.Null(c.ProximoIntento);
        Assert.Contains("10 intentos", c.DescripcionRespuestaSunat);
    }

    [Fact]
    public void Un_error_de_sunat_detiene_los_reintentos()
    {
        var c = Factura();

        c.RegistrarEnvio(ResultadoEnvio.DesdeFalla("1033", "Registrado previamente con otros datos"), Ahora);

        Assert.Equal(EstadoSunat.Error, c.Estado);
        Assert.Equal("1033", c.CodigoRespuestaSunat);
        Assert.Null(c.ProximoIntento);
    }

    private static string RespuestaConsulta(string codigo, string mensaje, byte[]? cdr) =>
        $"""
        <S:Envelope xmlns:S="http://schemas.xmlsoap.org/soap/envelope/"><S:Body>
        <ns2:getStatusCdrResponse xmlns:ns2="http://service.sunat.gob.pe"><statusCdr>
        {(cdr is null ? "" : $"<content>{Convert.ToBase64String(cdr)}</content>")}
        <statusCode>{codigo}</statusCode><statusMessage>{mensaje}</statusMessage>
        </statusCdr></ns2:getStatusCdrResponse>
        </S:Body></S:Envelope>
        """;

    [Fact]
    public void La_consulta_con_cdr_trae_el_resultado_y_el_numero_al_que_se_refiere()
    {
        var r = ClienteSunat.InterpretarConsulta(RespuestaConsulta("0001", "El comprobante existe y está aceptado.", Cdr("0", "Aceptada")))!;

        Assert.Equal("0001", r.Codigo);
        Assert.Equal(TipoResultadoEnvio.Aceptado, r.Cdr!.Tipo);
        Assert.Equal("F001-1", r.Cdr.Referencia);
    }

    [Fact]
    public void La_consulta_sin_cdr_trae_solo_codigo_y_mensaje()
    {
        var r = ClienteSunat.InterpretarConsulta(RespuestaConsulta("0011", "El comprobante no existe", null))!;

        Assert.Null(r.Cdr);
        Assert.Equal("0011", r.Codigo);
        Assert.Equal("El comprobante no existe", r.Mensaje);
    }

    [Fact]
    public void La_consulta_entiende_un_fault_y_rechaza_lo_irreconocible()
    {
        var r = ClienteSunat.InterpretarConsulta(Falla("soap-env:Client.0102", "Usuario o contraseña incorrectos"))!;

        Assert.Equal("0102", r.Codigo);
        Assert.Null(r.Cdr);
        Assert.Null(ClienteSunat.InterpretarConsulta("<html>Bad gateway</html>"));
    }

    [Fact]
    public async Task La_consulta_usa_getStatusCdr_con_los_campos_del_wsdl()
    {
        string? cuerpo = null, accion = null;
        Uri? url = null;
        var http = new HttpClient(new ManejadorFalso(async req =>
        {
            cuerpo = await req.Content!.ReadAsStringAsync();
            accion = req.Headers.GetValues("SOAPAction").Single();
            url = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(RespuestaConsulta("0011", "No existe", null)) };
        }));
        var cliente = new ClienteSunat(http,
            Options.Create(new OpcionesSunat { Usuario = "20000000001USUARIO1", Clave = "x" }), NullLogger<ClienteSunat>.Instance);

        await cliente.ConsultarCdrAsync("20000000001", TipoComprobante.Factura, "F001", 5);

        Assert.Equal("urn:getStatusCdr", accion);
        Assert.Equal(OpcionesSunat.UrlConsultaProduccion, url!.ToString());
        var operacion = XDocument.Parse(cuerpo!).Descendants(XName.Get("getStatusCdr", "http://service.sunat.gob.pe")).Single();
        // Los hijos van sin espacio de nombres (elementFormDefault unqualified en el XSD de SUNAT).
        Assert.Equal(["rucComprobante", "tipoComprobante", "serieComprobante", "numeroComprobante"],
            operacion.Elements().Select(e => e.Name.ToString()));
        Assert.Equal(["20000000001", "01", "F001", "5"], operacion.Elements().Select(e => e.Value));
    }

    [Fact]
    public async Task Sin_credenciales_de_produccion_la_consulta_explica_el_motivo()
    {
        // Así responde SUNAT de verdad al usuario de pruebas MODDATOS: 401 y texto plano.
        var http = new HttpClient(new ManejadorFalso(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("Authentication Failed") })));
        var cliente = new ClienteSunat(http, Options.Create(new OpcionesSunat()), NullLogger<ClienteSunat>.Instance);

        var r = await cliente.ConsultarCdrAsync("20000000001", TipoComprobante.Factura, "F001", 1);

        Assert.Null(r.Cdr);
        Assert.Equal(ClienteSunat.ErrorCredencialesConsulta, r.Mensaje);
    }

    [Fact]
    public void Una_consulta_con_cdr_resuelve_un_comprobante_en_error_sin_contar_como_intento()
    {
        var c = Factura();
        c.RegistrarEnvio(ResultadoEnvio.DesdeFalla("1033", "Registrado previamente con otros datos"), Ahora);

        c.RegistrarConsulta(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [5]) with { Referencia = "F001-1" }, Ahora);

        Assert.Equal(EstadoSunat.Aceptado, c.Estado);
        Assert.Equal([5], c.Cdr);
        Assert.Equal(1, c.IntentosEnvio);
    }

    [Fact]
    public void No_se_guarda_el_cdr_de_otro_numero_ni_se_cambia_un_estado_definitivo()
    {
        var c = Factura();
        c.RegistrarEnvio(ResultadoEnvio.DesdeFalla("1033", "Registrado previamente"), Ahora);

        Assert.Throws<DomainException>(() =>
            c.RegistrarConsulta(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [5]) with { Referencia = "F001-99" }, Ahora));
        Assert.Equal(EstadoSunat.Error, c.Estado);

        c.RegistrarConsulta(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [5]), Ahora);
        Assert.Throws<DomainException>(() => c.RegistrarConsulta(ResultadoEnvio.DesdeCdr("2800", "Rechazada", [], [5]), Ahora));
    }

    private sealed class ManejadorFalso(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            responder(request);
    }
}
