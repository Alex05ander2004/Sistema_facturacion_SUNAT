using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class ResumenDiarioTests
{
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Sac = GeneradorXmlBaja.Sac;
    private static readonly DateOnly Emision = new(2026, 12, 5);
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    private static readonly Producto Tijeras = Producto.Crear("P1", "Tijeras", "NIU", 50m);
    private static readonly Cliente Varios = Cliente.Crear(TipoDocumentoIdentidad.SinDocumento, "-", "CLIENTES VARIOS", null);

    /// <summary>Boleta por resumen con id fijo: en la base lo pondría PostgreSQL.</summary>
    private static Comprobante Boleta(int id, DateOnly? fecha = null, ModoEnvioBoletas modo = ModoEnvioBoletas.ResumenDiario)
    {
        var b = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"), Varios, fecha ?? Emision, [(Tijeras, 1m)]);
        typeof(Comprobante).GetProperty(nameof(Comprobante.Id))!.SetValue(b, id);
        b.AplicarModoEnvio(modo);
        return b;
    }

    private static ResultadoEnvio Cdr(string codigo, string referencia = "RC-20261206-1") =>
        ResultadoEnvio.DesdeCdr(codigo, $"El Resumen diario {referencia}, ha sido aceptado", [], [1, 2]) with { Referencia = referencia };

    [Fact]
    public void Solo_las_series_b_van_por_resumen_y_entonces_no_se_envian_solas()
    {
        var f = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"),
            Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null), Emision, [(Tijeras, 1m)]);
        f.AplicarModoEnvio(ModoEnvioBoletas.ResumenDiario);
        Assert.False(f.PorResumen);
        Assert.False(Boleta(1, modo: ModoEnvioBoletas.Individual).PorResumen);

        var b = Boleta(1);
        Assert.True(b.PorResumen);
        var ex = Assert.Throws<DomainException>(() => b.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora));
        Assert.Contains("resumen diario", ex.Message);
    }

    [Fact]
    public void Un_resumen_aceptado_deja_aceptadas_todas_sus_boletas_con_su_constancia()
    {
        var b1 = Boleta(1);
        var b2 = Boleta(2);

        var r = ResumenDiario.Crear([b2, b1], Hoy, 1);

        Assert.Equal("RC-20261206-1", r.Identificador);
        Assert.Equal(Emision, r.FechaEmision);
        Assert.Equal(["B001-1", "B001-1"], r.Lineas.Select(l => l.ComprobanteNumero));
        Assert.Equal([1, 2], r.Lineas.Select(l => l.ComprobanteId));
        Assert.True(b1.ResumenEnCurso);
        Assert.False(b1.PorInformarEnResumen);
        Assert.Throws<DomainException>(() => ResumenDiario.Crear([b1], Hoy, 2));

        r.RegistrarEnvio("1702390123456", null, [b1, b2], Ahora);
        r.RegistrarEstado(Cdr("0"), [b1, b2], Ahora);

        Assert.Equal(EstadoBaja.Aceptada, r.Estado);
        Assert.All(new[] { b1, b2 }, b =>
        {
            Assert.Equal(EstadoSunat.Aceptado, b.Estado);
            Assert.False(b.ResumenEnCurso);
            Assert.NotNull(b.Cdr);
            Assert.StartsWith("Informado en el resumen diario RC-20261206-1", b.DescripcionRespuestaSunat);
        });
    }

    [Fact]
    public void Si_sunat_rechaza_el_resumen_las_boletas_quedan_en_error_y_pueden_ir_en_otro()
    {
        var b = Boleta(1);
        var r = ResumenDiario.Crear([b], Hoy, 1);
        r.RegistrarEnvio("123", null, [b], Ahora);

        r.RegistrarEstado(Cdr("2223"), [b], Ahora);

        Assert.Equal(EstadoBaja.Rechazada, r.Estado);
        Assert.Equal(EstadoSunat.Error, b.Estado);
        Assert.Contains("RC-20261206-1 no se completó", b.DescripcionRespuestaSunat);
        Assert.True(b.PorInformarEnResumen);

        var otro = ResumenDiario.Crear([b], Hoy, 2);
        Assert.Equal(EstadoSunat.Pendiente, b.Estado);
        Assert.Equal("RC-20261206-2", otro.Identificador);
    }

    [Fact]
    public void Un_resumen_solo_lleva_boletas_por_resumen_de_una_misma_fecha()
    {
        var ex = Assert.Throws<DomainException>(() => ResumenDiario.Crear([Boleta(1), Boleta(2, Hoy)], Hoy, 1));
        Assert.Contains("mismo día", ex.Message);
        Assert.Throws<DomainException>(() => ResumenDiario.Crear([Boleta(1, modo: ModoEnvioBoletas.Individual)], Hoy, 1));
        Assert.Throws<DomainException>(() => ResumenDiario.Crear([], Hoy, 1));
        Assert.Equal(new DateOnly(2026, 12, 12), ResumenDiario.FechaLimite(Emision));
    }

    [Fact]
    public void El_xml_informa_cada_comprobante_con_estado_1_y_su_numero_de_linea()
    {
        var b = Boleta(1, modo: ModoEnvioBoletas.Individual); // enviada sola, antes de pasar al resumen diario
        b.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        var nota = Comprobante.EmitirNotaCredito(Serie.Crear(TipoComprobante.NotaCredito, "BC01"), b, [],
            MotivoNotaCredito.AnulacionOperacion, "Anulación", Emision, []);
        typeof(Comprobante).GetProperty(nameof(Comprobante.Id))!.SetValue(nota, 3);
        nota.AplicarModoEnvio(ModoEnvioBoletas.ResumenDiario);
        var b2 = Boleta(2);

        var r = ResumenDiario.Crear([nota, b2], Hoy, 4);
        var raiz = XDocument.Parse(new GeneradorXmlBaja().Generar(r, [nota, b2], Emisor)).Root!;

        Assert.Equal("RC-20261206-4", raiz.Element(Cbc + "ID")!.Value);
        Assert.Equal("2026-12-05", raiz.Element(Cbc + "ReferenceDate")!.Value);
        Assert.Equal("2026-12-06", raiz.Element(Cbc + "IssueDate")!.Value);
        var lineas = raiz.Elements(Sac + "SummaryDocumentsLine").ToList();
        Assert.Equal(["1", "2"], lineas.Select(l => l.Element(Cbc + "LineID")!.Value));
        // Primero las boletas, luego las notas.
        Assert.Equal(["03", "07"], lineas.Select(l => l.Element(Cbc + "DocumentTypeCode")!.Value));
        Assert.All(lineas, l => Assert.Equal("1", l.Element(Cac + "Status")!.Element(Cbc + "ConditionCode")!.Value));
        Assert.Equal("B001-1", lineas[1].Descendants(Cac + "InvoiceDocumentReference").Single().Element(Cbc + "ID")!.Value);
        Assert.Equal("59.00", lineas[0].Element(Sac + "TotalAmount")!.Value);
    }
}
