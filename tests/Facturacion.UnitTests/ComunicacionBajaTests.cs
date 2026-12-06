using System.IO.Compression;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Firma;
using Facturacion.Infrastructure.Sunat;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class ComunicacionBajaTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Sac = GeneradorXmlBaja.Sac;
    private static readonly DateOnly Emision = new(2026, 12, 1);
    private static readonly DateOnly Hoy = new(2026, 12, 5);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static Comprobante Aceptado(string serie = "F001", TipoComprobante tipo = TipoComprobante.Factura)
    {
        var cliente = tipo == TipoComprobante.Factura
            ? Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null)
            : Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "-", "CLIENTES VARIOS", null);
        var c = Comprobante.Emitir(Serie.Crear(tipo, serie), cliente, Emision, [(Producto.Crear("P1", "Tijeras", "NIU", 50m), 1m)]);
        c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return c;
    }

    private static ComunicacionBaja Baja(Comprobante c, DateOnly? hoy = null, IReadOnlyCollection<Comprobante>? notas = null) =>
        ComunicacionBaja.Crear(c, notas ?? [], "Error en la descripción", hoy ?? Hoy, 1);

    private static ResultadoEnvio CdrDeBaja(string codigo, string referencia = "RA-20261205-1") =>
        ResultadoEnvio.DesdeCdr(codigo, $"La Comunicacion de baja {referencia}, ha sido aceptada", [], [1, 2])
            with { Referencia = referencia };

    [Fact]
    public void Una_baja_aceptada_deja_al_comprobante_dado_de_baja()
    {
        var f = Aceptado();
        var baja = Baja(f);

        Assert.Equal("RA-20261205-1", baja.Identificador);
        Assert.Equal("20000000001-RA-20261205-1", baja.NombreArchivo(Emisor.Ruc));
        Assert.Equal("F001-1", baja.ComprobanteNumero);
        Assert.True(f.BajaEnCurso);

        baja.RegistrarEnvio("1702390123456", null, f, Ahora);
        Assert.Equal(EstadoBaja.EnProceso, baja.Estado);
        Assert.Equal("1702390123456", baja.Ticket);

        baja.RegistrarEstado(CdrDeBaja("0"), f, Ahora);

        Assert.Equal(EstadoBaja.Aceptada, baja.Estado);
        Assert.NotNull(baja.Cdr);
        Assert.Equal(EstadoSunat.Anulado, f.Estado);
        Assert.False(f.BajaEnCurso);
        Assert.False(f.EstaVigente);
    }

    [Fact]
    public void Mientras_la_baja_esta_en_curso_no_se_emiten_notas_y_al_rechazarse_el_comprobante_sigue_vigente()
    {
        var f = Aceptado();
        var baja = Baja(f);
        baja.RegistrarEnvio("123", null, f, Ahora);

        var nota = Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [], MotivoNotaCredito.AnulacionOperacion, "x", Hoy, []));
        Assert.Contains("baja en curso", nota.Message);
        Assert.Throws<DomainException>(() => Baja(f));

        baja.RegistrarEstado(CdrDeBaja("2105"), f, Ahora);

        Assert.Equal(EstadoBaja.Rechazada, baja.Estado);
        Assert.Equal(EstadoSunat.Aceptado, f.Estado);
        Assert.False(f.BajaEnCurso);
    }

    [Fact]
    public void Solo_comprobantes_aceptados_dentro_del_plazo_y_sin_notas_vigentes()
    {
        var pendiente = Assert.Throws<DomainException>(() => Baja(Comprobante.Emitir(
            Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Emision,
            [(Producto.Crear("P1", "Tijeras", "NIU", 50m), 1m)])));
        var vencido = Assert.Throws<DomainException>(() => Baja(Aceptado(), hoy: Emision.AddDays(8)));
        var sinMotivo = Assert.Throws<DomainException>(() => ComunicacionBaja.Crear(Aceptado(), [], " ", Hoy, 1));
        var largo = Assert.Throws<DomainException>(() => ComunicacionBaja.Crear(Aceptado(), [], new string('x', 101), Hoy, 1));

        Assert.Contains("aceptado", pendiente.Message);
        Assert.Contains("venció el 08/12/2026", vencido.Message);
        Assert.Contains("Explica", sinMotivo.Message);
        Assert.Contains("100", largo.Message);
        // El séptimo día todavía está en plazo.
        Assert.Equal(EstadoBaja.Pendiente, Baja(Aceptado(), hoy: Emision.AddDays(7)).Estado);
        Assert.Equal(Emision.AddDays(7), ComunicacionBaja.FechaLimite(Aceptado()));
        Assert.Equal(Emision.AddDays(7), ComunicacionBaja.FechaLimite(Aceptado("B001", TipoComprobante.Boleta)));

        // Una nota vigente lo impide; una rechazada no cuenta. La nota de una factura sí se da de baja.
        var f = Aceptado();
        var credito = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [], MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);
        var conNota = Assert.Throws<DomainException>(() => Baja(f, notas: [credito]));
        Assert.Contains("FC01-1", conNota.Message);

        credito.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        Assert.Equal("FC01-1", Baja(credito).ComprobanteNumero);

        var rechazada = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [], MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);
        rechazada.RegistrarEnvio(ResultadoEnvio.DesdeCdr("2116", "Rechazada", [], [1]), Ahora);
        Assert.Equal(EstadoBaja.Pendiente, Baja(f, notas: [rechazada]).Estado);
    }

    [Fact]
    public void Una_baja_dada_no_cuenta_como_nota_vigente_ni_como_devolucion()
    {
        var f = Aceptado();
        var credito = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [], MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);
        credito.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        var baja = Baja(credito);
        baja.RegistrarEnvio("1", null, credito, Ahora);
        baja.RegistrarEstado(CdrDeBaja("0"), credito, Ahora);

        // Con la nota dada de baja, el total vuelve a estar disponible para otra nota de anulación.
        var otra = Comprobante.EmitirNotaCredito(
            Serie.Crear(TipoComprobante.NotaCredito, "FC01"), f, [credito], MotivoNotaCredito.AnulacionOperacion, "Anulada", Hoy, []);
        Assert.Equal(f.Total, otra.Total);
    }

    [Fact]
    public void Sin_respuesta_reintenta_y_tras_el_maximo_pasa_a_error_liberando_el_comprobante()
    {
        var f = Aceptado();
        var baja = Baja(f);

        baja.RegistrarEnvio(null, ResultadoEnvio.SinRespuesta("timeout"), f, Ahora);
        Assert.Equal(EstadoBaja.Pendiente, baja.Estado);
        Assert.Equal(Ahora.AddMinutes(1), baja.ProximoIntento);

        baja.RegistrarEnvio("777", null, f, Ahora);
        var enProceso = new ResultadoEnvio(TipoResultadoEnvio.FalloTemporal, "98", "SUNAT aún procesa el ticket.", [], null);
        baja.RegistrarEstado(enProceso, f, Ahora);
        Assert.Equal(EstadoBaja.EnProceso, baja.Estado);
        Assert.Equal(Ahora.AddMinutes(1), baja.ProximoIntento);
        Assert.Contains("777", baja.DescripcionRespuesta);

        for (var i = 1; i < ComunicacionBaja.MaximoIntentos; i++)
            baja.RegistrarEstado(enProceso, f, Ahora);

        Assert.Equal(EstadoBaja.Error, baja.Estado);
        Assert.Contains("Operaciones en Línea", baja.DescripcionRespuesta);
        Assert.Equal(EstadoSunat.Aceptado, f.Estado);
        Assert.False(f.BajaEnCurso);
    }

    [Fact]
    public void Una_falla_del_envio_o_un_cdr_ajeno_no_dan_de_baja()
    {
        var f = Aceptado();
        var baja = Baja(f);
        baja.RegistrarEnvio("1", null, f, Ahora);

        var ajeno = Assert.Throws<DomainException>(() => baja.RegistrarEstado(CdrDeBaja("0", "RA-20261205-9"), f, Ahora));
        Assert.Contains("RA-20261205-9", ajeno.Message);
        Assert.Equal(EstadoSunat.Aceptado, f.Estado);

        var g = Aceptado();
        var otra = Baja(g);
        otra.RegistrarEnvio(null, ResultadoEnvio.DesdeFalla("0151", "El nombre del archivo ZIP es incorrecto"), g, Ahora);
        otra.RegistrarEnvio(null, ResultadoEnvio.DesdeFalla("0151", "x"), g, Ahora);
        // 0151 está entre 0100 y 0199: se reintenta, con espera creciente.
        Assert.Equal(EstadoBaja.Pendiente, otra.Estado);
        Assert.Equal(Ahora.AddMinutes(2), otra.ProximoIntento);
        Assert.True(g.BajaEnCurso);

        // Un error de formato (0306) termina la comunicación.
        var h = Aceptado();
        var tercera = Baja(h);
        tercera.RegistrarEnvio(null, ResultadoEnvio.DesdeFalla("0306", "No se puede leer el XML"), h, Ahora);
        Assert.Equal(EstadoBaja.Error, tercera.Estado);
        Assert.False(h.BajaEnCurso);
    }

    [Fact]
    public void El_xml_es_un_voideddocuments_firmable()
    {
        var f = Aceptado();
        var baja = Baja(f);

        var xml = new GeneradorXmlBaja().Generar(baja, f, Emisor);
        var raiz = XDocument.Parse(xml).Root!;

        Assert.Equal(GeneradorXmlBaja.Vd + "VoidedDocuments", raiz.Name);
        Assert.Equal("2.0", raiz.Element(Cbc + "UBLVersionID")!.Value);
        Assert.Equal("1.0", raiz.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal("RA-20261205-1", raiz.Element(Cbc + "ID")!.Value);
        Assert.Equal("2026-12-01", raiz.Element(Cbc + "ReferenceDate")!.Value);
        Assert.Equal("2026-12-05", raiz.Element(Cbc + "IssueDate")!.Value);
        Assert.Equal("20000000001", raiz.Descendants(Cbc + "CustomerAssignedAccountID").Single().Value);
        var linea = raiz.Element(Sac + "VoidedDocumentsLine")!;
        Assert.Equal("01", linea.Element(Cbc + "DocumentTypeCode")!.Value);
        Assert.Equal("F001", linea.Element(Sac + "DocumentSerialID")!.Value);
        Assert.Equal("1", linea.Element(Sac + "DocumentNumberID")!.Value);
        Assert.Equal("Error en la descripción", linea.Element(Sac + "VoidReasonDescription")!.Value);

        var firmado = new FirmadorXml(FirmadorXml.CrearCertificadoDePrueba(Emisor.Ruc)).Firmar(xml);
        Assert.Contains("SignatureValue", firmado.Xml);
    }

    [Fact]
    public void Una_boleta_o_su_nota_se_da_de_baja_con_un_resumen_diario_en_estado_anulado()
    {
        var boleta = Aceptado("B001", TipoComprobante.Boleta);
        var baja = ComunicacionBaja.Crear(boleta, [], "Venta no realizada", Hoy, 2);

        Assert.Equal(MedioBaja.ResumenDiario, baja.Medio);
        Assert.Equal("RC-20261205-2", baja.Identificador);
        Assert.Equal("20000000001-RC-20261205-2", baja.NombreArchivo(Emisor.Ruc));
        Assert.Equal(MedioBaja.ComunicacionBaja, ComunicacionBaja.MedioPara(Aceptado()));

        var raiz = XDocument.Parse(new GeneradorXmlBaja().Generar(baja, boleta, Emisor)).Root!;
        Assert.Equal(GeneradorXmlBaja.Sd + "SummaryDocuments", raiz.Name);
        Assert.Equal("1.1", raiz.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal("RC-20261205-2", raiz.Element(Cbc + "ID")!.Value);
        Assert.Equal("2026-12-01", raiz.Element(Cbc + "ReferenceDate")!.Value);
        var linea = raiz.Element(Sac + "SummaryDocumentsLine")!;
        Assert.Equal("03", linea.Element(Cbc + "DocumentTypeCode")!.Value);
        Assert.Equal("B001-1", linea.Element(Cbc + "ID")!.Value);
        Assert.Equal("-", linea.Descendants(Cbc + "CustomerAssignedAccountID").Single().Value);
        Assert.Equal("0", linea.Descendants(Cbc + "AdditionalAccountID").Single().Value);
        Assert.Equal("3", linea.Descendants(Cbc + "ConditionCode").Single().Value);
        Assert.Equal("59.00", linea.Element(Sac + "TotalAmount")!.Value);
        Assert.Equal("50.00", linea.Element(Sac + "BillingPayment")!.Element(Cbc + "PaidAmount")!.Value);
        Assert.Equal("01", linea.Element(Sac + "BillingPayment")!.Element(Cbc + "InstructionID")!.Value);
        Assert.Equal("9.00", linea.Element(GeneradorXmlUbl.Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        // Sin la tasa, SUNAT rechaza el resumen con el error 2992.
        Assert.Equal("18.00", linea.Descendants(Cbc + "Percent").Single().Value);
        Assert.Empty(linea.Elements(GeneradorXmlUbl.Cac + "BillingReference"));

        // La nota de débito de una boleta, con un concepto inafecto, lleva la boleta que modifica.
        var debito = Comprobante.EmitirNotaDebito(
            Serie.Crear(TipoComprobante.NotaDebito, "BD01"), Aceptado("B001", TipoComprobante.Boleta),
            MotivoNotaDebito.InteresesMora, "Mora", Hoy,
            [("Intereses", 1m, 2.5m, Afectacion.Inafecto)]);
        debito.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        var bajaNota = ComunicacionBaja.Crear(debito, [], "Intereses mal calculados", Hoy, 3);
        var lineaNota = XDocument.Parse(new GeneradorXmlBaja().Generar(bajaNota, debito, Emisor)).Root!
            .Element(Sac + "SummaryDocumentsLine")!;

        Assert.Equal("08", lineaNota.Element(Cbc + "DocumentTypeCode")!.Value);
        Assert.Equal("B001-1", lineaNota.Descendants(GeneradorXmlUbl.Cac + "InvoiceDocumentReference").Single().Element(Cbc + "ID")!.Value);
        var pagos = lineaNota.Elements(Sac + "BillingPayment").ToList();
        Assert.Equal("03", Assert.Single(pagos).Element(Cbc + "InstructionID")!.Value);
        Assert.Equal("2.50", pagos[0].Element(Cbc + "PaidAmount")!.Value);
    }

    private static string Sobre(string cuerpo) =>
        $"""<S:Envelope xmlns:S="http://schemas.xmlsoap.org/soap/envelope/"><S:Body>{cuerpo}</S:Body></S:Envelope>""";

    private static byte[] ZipCdr(string codigo, string referencia)
    {
        XNamespace ar = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        XNamespace cac = GeneradorXmlUbl.Cac;
        var xml = new XElement(ar + "ApplicationResponse",
            new XElement(cac + "DocumentResponse",
                new XElement(cac + "Response",
                    new XElement(Cbc + "ReferenceID", referencia),
                    new XElement(Cbc + "ResponseCode", codigo),
                    new XElement(Cbc + "Description", $"La Comunicacion de baja {referencia}, ha sido aceptada"))));
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry($"R-20000000001-{referencia}.xml").Open());
            w.Write(xml.ToString());
        }
        return ms.ToArray();
    }

    [Fact]
    public void Lee_el_ticket_y_los_estados_de_getstatus()
    {
        var ticket = ClienteSunat.InterpretarResumen(Sobre(
            """<ns2:sendSummaryResponse xmlns:ns2="http://service.sunat.gob.pe"><ticket>1702390123456</ticket></ns2:sendSummaryResponse>"""))!;
        Assert.Equal("1702390123456", ticket.Ticket);

        var falla = ClienteSunat.InterpretarResumen(Sobre(
            "<S:Fault><faultcode>S:Client.0306</faultcode><faultstring>No se puede leer el XML</faultstring></S:Fault>"))!;
        Assert.Null(falla.Ticket);
        Assert.Equal(TipoResultadoEnvio.Error, falla.Falla!.Tipo);

        var enProceso = ClienteSunat.InterpretarTicket(Sobre(
            """<ns2:getStatusResponse xmlns:ns2="http://service.sunat.gob.pe"><status><statusCode>98</statusCode></status></ns2:getStatusResponse>"""))!;
        Assert.Equal(TipoResultadoEnvio.FalloTemporal, enProceso.Tipo);
        Assert.Equal("98", enProceso.Codigo);

        var cdr = Convert.ToBase64String(ZipCdr("0", "RA-20261205-1"));
        var aceptada = ClienteSunat.InterpretarTicket(Sobre(
            $"""<ns2:getStatusResponse xmlns:ns2="http://service.sunat.gob.pe"><status><content>{cdr}</content><statusCode>0</statusCode></status></ns2:getStatusResponse>"""))!;
        Assert.Equal(TipoResultadoEnvio.Aceptado, aceptada.Tipo);
        Assert.Equal("RA-20261205-1", aceptada.Referencia);

        var noExiste = ClienteSunat.InterpretarTicket(Sobre(
            "<S:Fault><faultcode>S:Client.0127</faultcode><faultstring>El ticket no existe</faultstring></S:Fault>"))!;
        Assert.Equal(TipoResultadoEnvio.Error, noExiste.Tipo);
    }
}
