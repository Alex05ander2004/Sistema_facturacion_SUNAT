using System.Globalization;
using Facturacion.Application;
using Facturacion.Domain;
using Facturacion.Infrastructure.Ubl;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Facturacion.Infrastructure.Pdf;

/// <summary>
/// Representación impresa de la factura, boleta o nota de crédito o débito en A4: datos del emisor, recuadro con RUC
/// y número, cliente, detalle, totales, importe en letras, código QR y valor resumen (hash).
/// Todo sale del comprobante guardado, no de los catálogos actuales: el PDF de un
/// comprobante viejo es igual aunque luego cambien precios o clientes.
/// </summary>
public sealed class GeneradorPdf : IGeneradorPdf
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string ColorPrincipal = "#1F3A5F";
    private const string ColorBorde = "#C8CED6";
    private const string ColorFondo = "#F2F4F7";

    static GeneradorPdf()
    {
        // Licencia Community de QuestPDF: gratuita para empresas con ingresos anuales menores a USD 1 millón.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Generar(Comprobante c, Emisor emisor) => Documento(c, emisor).GeneratePdf();

    /// <summary>Imágenes PNG de cada página, para revisar el diseño sin abrir un visor de PDF.</summary>
    public IEnumerable<byte[]> GenerarImagenes(Comprobante c, Emisor emisor) =>
        Documento(c, emisor).GenerateImages(new ImageGenerationSettings { RasterDpi = 110 });

    private static Document Documento(Comprobante c, Emisor emisor) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Colors.Grey.Darken4));

            page.Header().Element(x => Cabecera(x, c, emisor));
            page.Content().PaddingVertical(14).Column(col =>
            {
                col.Spacing(12);
                col.Item().Element(x => DatosCliente(x, c));
                if (c.Tipo is TipoComprobante.NotaCredito or TipoComprobante.NotaDebito)
                    col.Item().Element(x => DocumentoModificado(x, c));
                col.Item().Element(x => Detalle(x, c));
                col.Item().Element(x => Totales(x, c));
                if (c.SujetoADetraccion)
                    col.Item().Element(x => Detraccion(x, c));
                if (c.FormaPago == FormaPago.Credito)
                    col.Item().Element(x => Cuotas(x, c));
                col.Item().Element(x => PieConQr(x, c, emisor));
            });
            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Colors.Grey.Darken1));
                t.Span($"Representación impresa de la {NombreTipo(c.Tipo).ToLowerInvariant()}. ");
                t.Span("Puede verificarla en www.sunat.gob.pe · Página ");
                t.CurrentPageNumber();
                t.Span(" de ");
                t.TotalPages();
            });
        }));

    private static void Cabecera(IContainer x, Comprobante c, Emisor e) => x.Row(row =>
    {
        row.RelativeItem().PaddingRight(16).Column(col =>
        {
            col.Item().Text(e.NombreComercial).FontSize(18).Bold().FontColor(ColorPrincipal);
            col.Item().Text(e.RazonSocial).SemiBold();
            col.Item().Text(e.Direccion);
            col.Item().Text($"{e.Distrito} - {e.Provincia} - {e.Departamento}");
        });

        row.ConstantItem(200).Border(1.5f).BorderColor(ColorPrincipal).Column(col =>
        {
            col.Item().PaddingTop(8).AlignCenter().Text($"R.U.C. {e.Ruc}").FontSize(12).Bold();
            col.Item().Background(ColorPrincipal).PaddingVertical(5).AlignCenter()
                .Text(NombreTipo(c.Tipo).ToUpperInvariant()).FontSize(11).Bold().FontColor(Colors.White);
            col.Item().PaddingVertical(8).AlignCenter().Text(c.Numero).FontSize(13).Bold();
        });
    });

    private static void DatosCliente(IContainer x, Comprobante c) =>
        x.Border(1).BorderColor(ColorBorde).Padding(8).Row(row =>
        {
            row.RelativeItem(3).Column(col =>
            {
                col.Spacing(2);
                Campo(col, c.ClienteTipoDocumento == TipoDocumentoIdentidad.Ruc ? "Razón social" : "Cliente", c.ClienteRazonSocial);
                if (c.ClienteTipoDocumento != TipoDocumentoIdentidad.SinDocumento)
                    Campo(col, c.ClienteTipoDocumento == TipoDocumentoIdentidad.Ruc ? "RUC" : "DNI", c.ClienteNumeroDocumento);
                if (c.ClienteDireccion is not null)
                    Campo(col, "Dirección", c.ClienteDireccion);
            });
            row.RelativeItem(2).Column(col =>
            {
                col.Spacing(2);
                Campo(col, "Fecha de emisión", c.FechaEmision.ToString("dd/MM/yyyy", Inv));
                Campo(col, "Moneda", Monedas.Nombre(c.Moneda));
                if (c.TipoCambio is { } tipoCambio)
                    Campo(col, "Tipo de cambio", TipoCambio.Formato(tipoCambio));
                if (c.Tipo == TipoComprobante.Factura || c.FormaPago == FormaPago.Credito)
                    Campo(col, "Forma de pago", c.FormaPago == FormaPago.Credito ? "Crédito" : "Contado");
            });
        });

    /// <summary>En una nota: el comprobante que modifica, el motivo (catálogo 09 o 10) y su sustento.</summary>
    private static void DocumentoModificado(IContainer x, Comprobante c) =>
        x.Border(1).BorderColor(ColorBorde).Background(ColorFondo).Padding(8).Column(col =>
        {
            col.Spacing(2);
            var tipo = c.ReferenciaTipo is { } t ? NombreTipo(t) : "Comprobante";
            var fecha = c.ReferenciaFecha?.ToString("dd/MM/yyyy", Inv) ?? "—";
            Campo(col, "Documento que modifica", $"{tipo} {c.ReferenciaNumero} del {fecha}");
            if (c.MotivoNota is { } motivo)
                Campo(col, "Motivo", $"{motivo.Codigo()} - {motivo.Descripcion()}");
            if (c.MotivoDebito is { } debito)
                Campo(col, "Motivo", $"{debito.Codigo()} - {debito.Descripcion()}");
            if (!string.IsNullOrWhiteSpace(c.SustentoNota))
                Campo(col, "Sustento", c.SustentoNota);
        });

    /// <summary>Venta al crédito: monto neto pendiente de pago y cada cuota con su vencimiento.</summary>
    private static void Cuotas(IContainer x, Comprobante c) =>
        x.Border(1).BorderColor(ColorBorde).Padding(8).Column(col =>
        {
            col.Spacing(4);
            col.Item().Text(t =>
            {
                // En una nota de ajuste (motivo 13), el monto y las cuotas reemplazan a los de la factura.
                t.Span(c.MotivoNota == MotivoNotaCredito.AjusteCuotas
                    ? "Nuevo monto neto pendiente de pago: "
                    : "Monto neto pendiente de pago: ").SemiBold();
                t.Span($"{Monedas.Simbolo(c.Moneda)} {Monto(c.MontoPendiente)}");
                t.Span(c.Cuotas.Count == 1 ? ", en una cuota" : $", en {c.Cuotas.Count} cuotas");
            });
            col.Item().Table(tabla =>
            {
                tabla.ColumnsDefinition(d =>
                {
                    d.ConstantColumn(60);
                    d.ConstantColumn(90);
                    d.ConstantColumn(90);
                    d.RelativeColumn();
                });
                tabla.Header(h =>
                {
                    h.Cell().Text("Cuota").SemiBold();
                    h.Cell().Text("Vencimiento").SemiBold();
                    h.Cell().AlignRight().Text("Monto").SemiBold();
                });
                foreach (var cuota in c.Cuotas.OrderBy(q => q.Numero))
                {
                    tabla.Cell().Text(cuota.Numero.ToString(Inv));
                    tabla.Cell().Text(cuota.Vencimiento.ToString("dd/MM/yyyy", Inv));
                    tabla.Cell().AlignRight().Text($"{Monedas.Simbolo(c.Moneda)} {Monto(cuota.Monto)}");
                    tabla.Cell();
                }
            });
        });

    /// <summary>Leyenda del SPOT y los datos del depósito que hace el cliente en el Banco de la Nación.</summary>
    private static void Detraccion(IContainer x, Comprobante c) =>
        x.Border(1).BorderColor(ColorBorde).Background(ColorFondo).Padding(8).Column(col =>
        {
            col.Spacing(2);
            col.Item().Text("Operación sujeta al Sistema de Pago de Obligaciones Tributarias con el Gobierno Central (detracción)").SemiBold();
            var servicio = Detracciones.Buscar(c.DetraccionCodigo);
            Campo(col, "Bien o servicio", $"{c.DetraccionCodigo} - {servicio?.Descripcion ?? "Servicio sujeto a detracción"}");
            Campo(col, "Porcentaje", $"{c.DetraccionPorcentaje!.Value.ToString("0.##", Inv)} %");
            Campo(col, "Monto de la detracción", $"S/ {Monto(c.DetraccionMonto!.Value)}");
            Campo(col, "Cuenta de detracciones en el Banco de la Nación", c.DetraccionCuenta!);
        });

    private static void Campo(ColumnDescriptor col, string etiqueta, string valor) =>
        col.Item().Text(t =>
        {
            t.Span($"{etiqueta}: ").SemiBold();
            t.Span(valor);
        });

    private static void Detalle(IContainer x, Comprobante c) => x.Table(tabla =>
    {
        tabla.ColumnsDefinition(cols =>
        {
            cols.ConstantColumn(48);  // cantidad
            cols.ConstantColumn(40);  // unidad
            cols.ConstantColumn(58);  // código
            cols.RelativeColumn();    // descripción
            cols.ConstantColumn(62);  // valor unitario
            cols.ConstantColumn(62);  // precio unitario
            cols.ConstantColumn(68);  // importe
        });

        tabla.Header(h =>
        {
            foreach (var (texto, derecha) in new[]
                     {
                         ("Cant.", true), ("Unid.", false), ("Código", false), ("Descripción", false),
                         ("V. unit.", true), ("P. unit.", true), ("Importe", true),
                     })
            {
                var celda = h.Cell().Background(ColorPrincipal).Padding(5);
                (derecha ? celda.AlignRight() : celda).Text(texto).Bold().FontColor(Colors.White);
            }
        });

        foreach (var l in c.Lineas)
        {
            string fondo = l.Orden % 2 == 0 ? ColorFondo : "#FFFFFF";
            IContainer Celda() => tabla.Cell().Background(fondo).BorderBottom(0.5f).BorderColor(ColorBorde).Padding(5);

            Celda().AlignRight().Text(l.Cantidad.ToString("0.####", Inv));
            Celda().Text(Unidad(l.UnidadMedida));
            Celda().Text(l.CodigoProducto);
            var notas = new List<string>();
            if (l.Afectacion != Afectacion.Gravado) notas.Add(l.Afectacion.Descripcion().ToLowerInvariant());
            if (l.Gratuita) notas.Add("bonificación, gratuito");
            Celda().Text(notas.Count == 0 ? l.Descripcion : $"{l.Descripcion} ({string.Join(", ", notas)})");
            // Lo entregado gratis muestra su valor referencial, pero no se cobra: precio e importe en cero.
            Celda().AlignRight().Text(l.ValorUnitario.ToString("#,##0.00##", Inv));
            Celda().AlignRight().Text(Monto(l.Gratuita ? 0m : l.PrecioUnitario));
            Celda().AlignRight().Text(Monto(l.Gratuita ? 0m : l.ValorVenta));
        }
    });

    private static void Totales(IContainer x, Comprobante c) => x.Row(row =>
    {
        row.RelativeItem().PaddingRight(16).AlignBottom().Text(t =>
        {
            t.Span("SON: ").SemiBold();
            t.Span(MontoEnLetras.Convertir(c.Total, Monedas.EnLetras(c.Moneda)));
            // Solo entrega bienes o servicios gratis: la leyenda del catálogo 52 (1002).
            if (c.EsGratuito)
                t.Span(Environment.NewLine + Catalogos.LeyendaGratuita).SemiBold();
        });

        row.ConstantItem(200).Border(1).BorderColor(ColorBorde).Column(col =>
        {
            void Linea(string etiqueta, decimal valor, bool total = false)
            {
                var fila = col.Item().Background(total ? ColorFondo : "#FFFFFF").PaddingHorizontal(8).PaddingVertical(4);
                fila.Row(r =>
                {
                    var izq = r.RelativeItem().Text(etiqueta);
                    var der = r.AutoItem().Text($"{Monedas.Simbolo(c.Moneda)} {Monto(valor)}");
                    if (total) { izq.Bold(); der.Bold(); }
                });
            }

            Linea("Op. gravada", c.TotalGravado);
            if (c.TotalExonerado > 0)
                Linea("Op. exonerada", c.TotalExonerado);
            if (c.TotalInafecto > 0)
                Linea("Op. inafecta", c.TotalInafecto);
            if (c.TotalGratuito > 0)
                Linea("Op. gratuita", c.TotalGratuito);
            Linea($"IGV ({Montos.TasaIgv * 100:0}%)", c.TotalIgv);
            Linea("Importe total", c.Total, total: true);
        });
    });

    private static void PieConQr(IContainer x, Comprobante c, Emisor e) =>
        x.Border(1).BorderColor(ColorBorde).Padding(8).Row(row =>
        {
            row.ConstantItem(96).Image(CodigoQr(ContenidoQr.Generar(c, e.Ruc)));
            row.RelativeItem().PaddingLeft(12).AlignMiddle().Column(col =>
            {
                col.Spacing(3);
                col.Item().Text(t =>
                {
                    t.Span("Valor resumen: ").SemiBold();
                    t.Span(c.HashFirma ?? "—");
                });
                col.Item().Text($"Representación impresa de la {NombreTipo(c.Tipo).ToLowerInvariant()}, " +
                                "generada a partir del XML firmado.");

                var (estado, color) = c.Estado switch
                {
                    EstadoSunat.Aceptado => ("Aceptado por SUNAT", Colors.Green.Darken2),
                    EstadoSunat.Pendiente => ("Pendiente de envío a SUNAT", Colors.Orange.Darken2),
                    EstadoSunat.Rechazado => ("RECHAZADO POR SUNAT: sin valor tributario", Colors.Red.Darken2),
                    EstadoSunat.Anulado => ("DADO DE BAJA ANTE SUNAT: sin valor tributario", Colors.Red.Darken2),
                    _ => ("NO RECIBIDO POR SUNAT: sin valor tributario", Colors.Red.Darken2),
                };
                col.Item().Text(estado).Bold().FontColor(color);
            });
        });

    private static byte[] CodigoQr(string texto)
    {
        using var generador = new QRCodeGenerator();
        using var datos = generador.CreateQrCode(texto, QRCodeGenerator.ECCLevel.Q);
        return new PngByteQRCode(datos).GetGraphic(10);
    }

    private static string NombreTipo(TipoComprobante tipo) => tipo switch
    {
        TipoComprobante.Factura => "Factura electrónica",
        TipoComprobante.Boleta => "Boleta de venta electrónica",
        TipoComprobante.NotaCredito => "Nota de crédito electrónica",
        TipoComprobante.NotaDebito => "Nota de débito electrónica",
        _ => tipo.ToString(),
    };

    private static string Unidad(string codigo) => codigo switch
    {
        Catalogos.UnidadBienes => "UND",
        Catalogos.UnidadServicios => "SERV",
        _ => codigo,
    };

    private static string Monto(decimal valor) => valor.ToString("#,##0.00", Inv);
}
