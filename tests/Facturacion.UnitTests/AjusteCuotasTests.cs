using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

/// <summary>Notas de crédito sobre facturas al crédito: el ajuste de cuotas (motivo 13) y lo que falta cobrar.</summary>
public class AjusteCuotasTests
{
    private static readonly XNamespace Nc = GeneradorXmlUbl.Nc;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly DateOnly Hoy = new(2026, 12, 6);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Serie SerieNotas = Serie.Crear(TipoComprobante.NotaCredito, "FC01");

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    // S/ 100.00 con IGV por hora.
    private static readonly Producto Servicio = Producto.Crear("SRV", "Servicio de catering por hora", "ZZ", 84.7458m);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);

    private static (decimal, DateOnly) Cuota(decimal monto, int dias) => (monto, Hoy.AddDays(dias));

    private static Comprobante Aceptar(Comprobante c)
    {
        c.RegistrarEnvio(ResultadoEnvio.DesdeCdr("0", "Aceptada", [], [1]), Ahora);
        return c;
    }

    /// <summary>6 horas (S/ 600.00) al crédito: S/ 300.00 a 30 días y S/ 300.00 a 60.</summary>
    private static Comprobante FacturaAlCredito()
    {
        var f = Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Servicio, 6m)]);
        f.VenderAlCredito([Cuota(300m, 30), Cuota(300m, 60)]);
        return Aceptar(f);
    }

    private static Comprobante Ajuste(Comprobante f, IReadOnlyList<Comprobante> previas, params (decimal, DateOnly)[] cuotas) =>
        Comprobante.EmitirNotaCredito(SerieNotas, f, previas, MotivoNotaCredito.AjusteCuotas, "El cliente pidió más plazo", Hoy, [],
            cuotas: cuotas);

    private static Comprobante Devolucion(Comprobante f, decimal horas, IReadOnlyCollection<Comprobante>? previas = null) =>
        Comprobante.EmitirNotaCredito(SerieNotas, f, previas ?? [], MotivoNotaCredito.DevolucionPorItem, "Se canceló una hora", Hoy,
            [(1, horas)]);

    [Fact]
    public void Sin_notas_el_cronograma_es_el_de_la_factura()
    {
        var f = FacturaAlCredito();

        var cronograma = Cobranza.Cronograma(f, []);

        Assert.Equal([300m, 300m], cronograma.Select(q => q.PorCobrar));
        Assert.All(cronograma, q => Assert.Same(f, q.Documento));
        Assert.Equal(600m, Cobranza.PorCobrar(f, []));
    }

    [Fact]
    public void Una_devolucion_rebaja_lo_por_cobrar_desde_la_ultima_cuota()
    {
        var f = FacturaAlCredito();
        var devolucion = Aceptar(Devolucion(f, 4m)); // S/ 400.00

        Assert.Equal([200m, 0m], Cobranza.Cronograma(f, [devolucion]).Select(q => q.PorCobrar));
    }

    [Fact]
    public void Lo_cobrado_no_se_rebaja_y_una_nota_rechazada_no_cuenta()
    {
        var f = FacturaAlCredito();
        f.CobrarCuota(1, Hoy);
        var devolucion = Devolucion(f, 1m); // S/ 100.00

        Assert.Equal([0m, 200m], Cobranza.Cronograma(f, [Aceptar(devolucion)]).Select(q => q.PorCobrar));

        var rechazada = Devolucion(f, 1m);
        rechazada.RegistrarEnvio(ResultadoEnvio.DesdeCdr("2800", "Rechazada", [], [1]), Ahora);
        Assert.Equal([0m, 300m], Cobranza.Cronograma(f, [rechazada]).Select(q => q.PorCobrar));
    }

    [Fact]
    public void Una_anulacion_deja_la_factura_sin_nada_por_cobrar()
    {
        var f = FacturaAlCredito();
        var anulacion = Aceptar(Comprobante.EmitirNotaCredito(
            SerieNotas, f, [], MotivoNotaCredito.AnulacionOperacion, "Se anuló el servicio", Hoy, []));

        Assert.Equal(0m, Cobranza.PorCobrar(f, [anulacion]));
    }

    [Fact]
    public void El_ajuste_reemplaza_las_cuotas_sin_cobrar_y_va_con_importes_en_cero()
    {
        var f = FacturaAlCredito();
        f.CobrarCuota(1, Hoy);

        var ajuste = Ajuste(f, [], Cuota(100m, 45), Cuota(100m, 75), Cuota(100m, 105));

        Assert.Equal(0m, ajuste.Total);
        Assert.Equal(FormaPago.Credito, ajuste.FormaPago);
        Assert.Equal(300m, ajuste.MontoPendiente);
        Assert.Equal("F001-1", ajuste.ReferenciaNumero);

        var cronograma = Cobranza.Cronograma(f, [Aceptar(ajuste)]);
        // La cuota ya cobrada queda como historia; las del ajuste pasan a regir.
        Assert.Equal([(f, 1), (ajuste, 1), (ajuste, 2), (ajuste, 3)], cronograma.Select(q => (q.Documento, q.Cuota.Numero)));
        Assert.Equal([0m, 100m, 100m, 100m], cronograma.Select(q => q.PorCobrar));
    }

    [Fact]
    public void El_ajuste_suma_lo_que_falta_cobrar_despues_de_las_notas()
    {
        var f = FacturaAlCredito();
        var devolucion = Aceptar(Devolucion(f, 1m)); // quedan S/ 500.00

        var error = Assert.Throws<DomainException>(() => Ajuste(f, [devolucion], Cuota(600m, 30)));
        Assert.Contains("deben sumar S/ 500.00, lo que falta cobrar de F001-1", error.Message);

        var ajuste = Aceptar(Ajuste(f, [devolucion], Cuota(250m, 30), Cuota(250m, 90)));
        Assert.Equal([250m, 250m], Cobranza.Cronograma(f, [devolucion, ajuste]).Select(q => q.PorCobrar));

        // Una devolución posterior al ajuste rebaja sus cuotas.
        var otra = Aceptar(Devolucion(f, 1m, [devolucion, ajuste]));
        Assert.Equal([250m, 150m], Cobranza.Cronograma(f, [devolucion, ajuste, otra]).Select(q => q.PorCobrar));
    }

    [Fact]
    public void Si_el_ajuste_se_rechaza_vuelve_el_cronograma_anterior()
    {
        var f = FacturaAlCredito();
        var ajuste = Ajuste(f, [], Cuota(600m, 90));
        ajuste.RegistrarEnvio(ResultadoEnvio.DesdeCdr("2800", "Rechazada", [], [1]), Ahora);

        var cronograma = Cobranza.Cronograma(f, [ajuste]);
        Assert.All(cronograma, q => Assert.Same(f, q.Documento));
    }

    [Fact]
    public void El_ajuste_solo_aplica_a_facturas_al_credito_con_saldo_y_lleva_cuotas_validas()
    {
        var contado = Aceptar(Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Servicio, 6m)]));
        Assert.Contains("al contado", Assert.Throws<DomainException>(() => Ajuste(contado, [], Cuota(600m, 30))).Message);

        var f = FacturaAlCredito();
        Assert.Contains("de 1 a 24", Assert.Throws<DomainException>(() => Ajuste(f, [])).Message);
        Assert.Contains("después de la anterior",
            Assert.Throws<DomainException>(() => Ajuste(f, [], Cuota(300m, 60), Cuota(300m, 30))).Message);

        f.CobrarCuota(1, Hoy);
        f.CobrarCuota(2, Hoy);
        Assert.Contains("ya no queda nada por cobrar", Assert.Throws<DomainException>(() => Ajuste(f, [], Cuota(1m, 30))).Message);

        Assert.Contains("Solo el ajuste", Assert.Throws<DomainException>(() => Comprobante.EmitirNotaCredito(
            SerieNotas, FacturaAlCredito(), [], MotivoNotaCredito.DescuentoGlobal, "x", Hoy, [], 10m, cuotas: [Cuota(1m, 30)])).Message);
    }

    [Fact]
    public void Un_ajuste_previo_no_impide_anular_la_factura()
    {
        var f = FacturaAlCredito();
        var ajuste = Aceptar(Ajuste(f, [], Cuota(600m, 90)));

        var anulacion = Comprobante.EmitirNotaCredito(
            SerieNotas, f, [ajuste], MotivoNotaCredito.AnulacionOperacion, "Se anuló el servicio", Hoy, []);

        Assert.Equal(600m, anulacion.Total);
        Assert.Equal(0m, Cobranza.PorCobrar(f, [ajuste, Aceptar(anulacion)]));
    }

    [Fact]
    public void El_xml_del_ajuste_lleva_motivo_13_importes_en_cero_y_las_nuevas_cuotas()
    {
        var ajuste = Ajuste(FacturaAlCredito(), [], Cuota(200m, 45), Cuota(400m, 75));

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(ajuste, Emisor)).Root!;

        Assert.Equal(Nc + "CreditNote", raiz.Name);
        Assert.Equal("13", raiz.Element(Cac + "DiscrepancyResponse")!.Element(Cbc + "ResponseCode")!.Value);
        var condiciones = raiz.Elements(Cac + "PaymentTerms").ToList();
        Assert.Equal(["Credito", "Cuota001", "Cuota002"], condiciones.Select(t => t.Element(Cbc + "PaymentMeansID")!.Value));
        Assert.Equal("600.00", condiciones[0].Element(Cbc + "Amount")!.Value);
        Assert.Equal("2027-02-19", condiciones[2].Element(Cbc + "PaymentDueDate")!.Value);
        Assert.Equal("0.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        Assert.Equal("0.00", raiz.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);

        var orden = raiz.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.True(orden.IndexOf("AccountingCustomerParty") < orden.IndexOf("PaymentTerms"));
        Assert.True(orden.LastIndexOf("PaymentTerms") < orden.IndexOf("TaxTotal"));
    }

    [Fact]
    public void El_pdf_del_ajuste_se_genera()
    {
        var ajuste = Ajuste(FacturaAlCredito(), [], Cuota(600m, 90));
        ajuste.RegistrarFirma("<CreditNote/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        var pdf = new GeneradorPdf().Generar(ajuste, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
