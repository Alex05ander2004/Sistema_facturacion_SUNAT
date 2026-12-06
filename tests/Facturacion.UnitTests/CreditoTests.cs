using System.Text;
using System.Xml.Linq;
using Facturacion.Domain;
using Facturacion.Infrastructure.Pdf;
using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class CreditoTests
{
    private static readonly XNamespace Cbc = GeneradorXmlUbl.Cbc;
    private static readonly XNamespace Cac = GeneradorXmlUbl.Cac;
    private static readonly DateOnly Hoy = new(2026, 12, 6);

    private static readonly Emisor Emisor = new()
    {
        Ruc = "20000000001", RazonSocial = "EMPRESA DEMO S.A.C.", NombreComercial = "DEMO",
        Ubigeo = "040101", Departamento = "AREQUIPA", Provincia = "AREQUIPA", Distrito = "AREQUIPA",
        Direccion = "CALLE FICTICIA 123",
    };

    // S/ 100.00 con IGV por hora.
    private static readonly Producto Servicio = Producto.Crear("SRV", "Servicio de catering por hora", "ZZ", 84.7458m);
    private static readonly Cliente ConRuc = Cliente.Crear(TipoDocumentoIdentidad.Ruc, "20000000002", "CLIENTE S.A.C.", null);
    private static readonly Cliente ConDni = Cliente.Crear(TipoDocumentoIdentidad.Dni, "00000001", "CLIENTE DE PRUEBA", null);

    private static Comprobante Factura(decimal horas) =>
        Comprobante.Emitir(Serie.Crear(TipoComprobante.Factura, "F001"), ConRuc, Hoy, [(Servicio, horas)]);

    private static (decimal, DateOnly) Cuota(decimal monto, int dias) => (monto, Hoy.AddDays(dias));

    [Fact]
    public void Una_factura_nace_al_contado_y_al_credito_guarda_sus_cuotas_numeradas()
    {
        var f = Factura(6m);
        Assert.Equal(FormaPago.Contado, f.FormaPago);

        f.VenderAlCredito([Cuota(300m, 30), Cuota(300m, 60)]);

        Assert.Equal(FormaPago.Credito, f.FormaPago);
        Assert.Equal(600.00m, f.MontoPendiente);
        Assert.Equal([1, 2], f.Cuotas.Select(c => c.Numero));
        Assert.Equal(["Cuota001", "Cuota002"], f.Cuotas.Select(c => c.Identificador));
        Assert.All(f.Cuotas, c => Assert.False(c.Cobrada));
    }

    [Fact]
    public void Con_detraccion_las_cuotas_suman_el_total_menos_lo_detraido()
    {
        var f = Factura(8m);
        f.SujetarADetraccion("037", "00-000-123456");

        Assert.Equal(704.00m, f.MontoPendiente);
        var error = Assert.Throws<DomainException>(() => f.VenderAlCredito([Cuota(800m, 30)]));
        Assert.Contains("el total menos la detracción", error.Message);

        f.VenderAlCredito([Cuota(352m, 30), Cuota(352m, 60)]);
        Assert.Equal(704.00m, f.Cuotas.Sum(c => c.Monto));
    }

    [Fact]
    public void Valida_montos_fechas_cantidad_de_cuotas_y_que_sea_factura()
    {
        Assert.Contains("deben sumar", Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([Cuota(500m, 30)])).Message);
        Assert.Contains("mayor que cero",
            Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([Cuota(600m, 30), Cuota(0m, 60)])).Message);
        Assert.Contains("dos decimales",
            Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([Cuota(299.995m, 30), Cuota(300.005m, 60)])).Message);
        Assert.Contains("después de la fecha de emisión",
            Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([Cuota(600m, 0)])).Message);
        Assert.Contains("después de la anterior",
            Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([Cuota(300m, 60), Cuota(300m, 30)])).Message);
        Assert.Contains("de 1 a 24", Assert.Throws<DomainException>(() => Factura(6m).VenderAlCredito([])).Message);
        Assert.Throws<DomainException>(() =>
            Factura(25m).VenderAlCredito(Enumerable.Range(1, 25).Select(i => Cuota(100m, i)).ToList()));

        var boleta = Comprobante.Emitir(Serie.Crear(TipoComprobante.Boleta, "B001"), ConDni, Hoy, [(Servicio, 6m)]);
        Assert.Contains("Solo las facturas", Assert.Throws<DomainException>(() => boleta.VenderAlCredito([Cuota(600m, 30)])).Message);

        var firmada = Factura(6m);
        firmada.RegistrarFirma("<Invoice/>", "hash");
        Assert.Throws<InvalidOperationException>(() => firmada.VenderAlCredito([Cuota(600m, 30)]));
    }

    [Fact]
    public void Cobra_y_deshace_el_cobro_de_una_cuota()
    {
        var f = Factura(6m);
        f.VenderAlCredito([Cuota(300m, 30), Cuota(300m, 60)]);

        f.CobrarCuota(1, Hoy.AddDays(25));
        Assert.Equal(Hoy.AddDays(25), f.Cuotas[0].FechaCobro);
        Assert.False(f.Cuotas[1].Cobrada);
        Assert.Contains("ya está cobrada", Assert.Throws<DomainException>(() => f.CobrarCuota(1, Hoy)).Message);
        Assert.Contains("anterior a la emisión", Assert.Throws<DomainException>(() => f.CobrarCuota(2, Hoy.AddDays(-1))).Message);
        Assert.Contains("cuota 3", Assert.Throws<DomainException>(() => f.CobrarCuota(3, Hoy)).Message);

        f.AnularCobroCuota(1);
        Assert.False(f.Cuotas[0].Cobrada);
        Assert.Contains("no está cobrada", Assert.Throws<DomainException>(() => f.AnularCobroCuota(1)).Message);

        Assert.Contains("al contado", Assert.Throws<DomainException>(() => Factura(6m).CobrarCuota(1, Hoy)).Message);
    }

    [Fact]
    public void El_xml_al_credito_lleva_el_monto_pendiente_y_cada_cuota_con_su_vencimiento()
    {
        var f = Factura(8m);
        f.SujetarADetraccion("037", "00-000-123456");
        f.VenderAlCredito([Cuota(352m, 30), Cuota(352m, 60)]);

        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(f, Emisor)).Root!;
        var condiciones = raiz.Elements(Cac + "PaymentTerms").ToList();

        Assert.Equal(["Detraccion", "FormaPago", "FormaPago", "FormaPago"], condiciones.Select(t => t.Element(Cbc + "ID")!.Value));
        Assert.Equal(["037", "Credito", "Cuota001", "Cuota002"], condiciones.Select(t => t.Element(Cbc + "PaymentMeansID")!.Value));
        Assert.Equal("704.00", condiciones[1].Element(Cbc + "Amount")!.Value);
        Assert.Null(condiciones[1].Element(Cbc + "PaymentDueDate"));
        Assert.Equal("352.00", condiciones[2].Element(Cbc + "Amount")!.Value);
        Assert.Equal("PEN", condiciones[2].Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);
        Assert.Equal("2027-01-05", condiciones[2].Element(Cbc + "PaymentDueDate")!.Value);
        Assert.Equal("2027-02-04", condiciones[3].Element(Cbc + "PaymentDueDate")!.Value);
    }

    [Fact]
    public void Al_contado_el_xml_no_lleva_monto_ni_cuotas()
    {
        var raiz = XDocument.Parse(new GeneradorXmlUbl().Generar(Factura(6m), Emisor)).Root!;

        var forma = Assert.Single(raiz.Elements(Cac + "PaymentTerms"));
        Assert.Equal("Contado", forma.Element(Cbc + "PaymentMeansID")!.Value);
        Assert.Null(forma.Element(Cbc + "Amount"));
    }

    [Fact]
    public void El_pdf_al_credito_se_genera()
    {
        var f = Factura(6m);
        f.VenderAlCredito([Cuota(300m, 30), Cuota(300m, 60)]);
        f.RegistrarFirma("<Invoice/>", "aYTP6G7kI5fhN8HMCOTC3HX9UfD70iqSJx85KxXGiBw=");

        var pdf = new GeneradorPdf().Generar(f, Emisor);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
