/** Formatos y textos compartidos por servidor y cliente. */

export type Estado = "Pendiente" | "Aceptado" | "Rechazado" | "Error" | "Anulado";

const numeros = new Intl.NumberFormat("es-PE", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Monedas que maneja el sistema (catálogo 02 de SUNAT). */
export const MONEDAS = {
  PEN: { simbolo: "S/", nombre: "Soles" },
  USD: { simbolo: "US$", nombre: "Dólares" },
} as const;

export type Moneda = keyof typeof MONEDAS;

/** Importe con el símbolo de su moneda: S/ 1,234.50 o US$ 1,234.50. Sin moneda, soles. */
export const formatoMonto = (monto: number, moneda: string = "PEN") =>
  `${MONEDAS[moneda as Moneda]?.simbolo ?? moneda} ${numeros.format(monto)}`;

/** "2026-12-04" → "04/12/2026", sin pasar por Date para no correr el día por la zona horaria. */
export const formatoFecha = (iso: string) => iso.slice(0, 10).split("-").reverse().join("/");

export const formatoFechaHora = (iso: string) =>
  new Intl.DateTimeFormat("es-PE", { dateStyle: "short", timeStyle: "short", timeZone: "America/Lima" }).format(
    new Date(iso),
  );

export const ESTADOS: Record<Estado, { etiqueta: string; clase: string; ayuda: string }> = {
  Pendiente: {
    etiqueta: "Pendiente",
    clase: "border-pendiente/45 bg-pendiente/6 text-pendiente",
    ayuda: "Firmado, esperando envío o reintento.",
  },
  Aceptado: {
    etiqueta: "Aceptado",
    clase: "border-aceptado/45 bg-aceptado/6 text-aceptado",
    ayuda: "SUNAT lo aceptó.",
  },
  Rechazado: {
    etiqueta: "Rechazado",
    clase: "border-rechazado/45 bg-rechazado/6 text-rechazado",
    ayuda: "SUNAT lo rechazó. El número queda usado.",
  },
  Error: {
    etiqueta: "Error",
    clase: "border-error/45 bg-error/8 text-error",
    ayuda: "SUNAT no lo recibió. Requiere revisión.",
  },
  Anulado: {
    etiqueta: "De baja",
    clase: "border-dashed border-numeradora/60 bg-transparent text-numeradora",
    ayuda: "SUNAT aceptó su baja: ya no tiene valor tributario.",
  },
};

export const TIPOS_DOCUMENTO = {
  Ruc: "RUC",
  Dni: "DNI",
  SinDocumento: "Sin documento",
} as const;

export const TIPOS_COMPROBANTE = {
  Factura: { corto: "Factura", largo: "Factura electrónica" },
  Boleta: { corto: "Boleta", largo: "Boleta de venta electrónica" },
  NotaCredito: { corto: "Nota de crédito", largo: "Nota de crédito electrónica" },
  NotaDebito: { corto: "Nota de débito", largo: "Nota de débito electrónica" },
} as const;

/** Motivos del catálogo 09 que emite el sistema, con su código SUNAT. */
export const MOTIVOS_NOTA = {
  AnulacionOperacion: {
    codigo: "01",
    nombre: "Anulación de la operación",
    ayuda: "La venta no se realizó o se deshizo por completo.",
    total: true,
    soloFactura: false,
  },
  AnulacionErrorRuc: {
    codigo: "02",
    nombre: "Anulación por error en el RUC",
    ayuda: "Se facturó a un RUC equivocado. Luego emite la factura correcta.",
    total: true,
    soloFactura: true,
  },
  DescuentoGlobal: {
    codigo: "04",
    nombre: "Descuento global",
    ayuda: "Rebajas un monto de toda la factura, como un pronto pago.",
    total: false,
    soloFactura: true,
  },
  DescuentoPorItem: {
    codigo: "05",
    nombre: "Descuento por ítem",
    ayuda: "Rebajas el precio de algunos ítems; nada se devuelve.",
    total: false,
    soloFactura: true,
  },
  DevolucionTotal: {
    codigo: "06",
    nombre: "Devolución total",
    ayuda: "El cliente devolvió todo lo comprado.",
    total: true,
    soloFactura: false,
  },
  DevolucionPorItem: {
    codigo: "07",
    nombre: "Devolución por ítem",
    ayuda: "El cliente devolvió parte: eliges qué y cuánto.",
    total: false,
    soloFactura: false,
  },
  AjusteCuotas: {
    codigo: "13",
    nombre: "Ajuste de montos y fechas de pago",
    ayuda: "Cambias las cuotas de lo que falta cobrar. No acredita importes.",
    total: false,
    soloFactura: true,
  },
} as const;

/** Afectación al IGV (catálogo 07). `operacion` es la fila del resumen de totales. */
export const AFECTACIONES = {
  Gravado: { codigo: "10", nombre: "Gravado", operacion: "Op. gravada", ayuda: "Lleva IGV (18 %)." },
  Exonerado: {
    codigo: "20",
    nombre: "Exonerado",
    operacion: "Op. exonerada",
    ayuda: "La ley lo libera del IGV: libros, papa y otros productos agrícolas frescos, ventas en la Amazonía.",
  },
  Inafecto: {
    codigo: "30",
    nombre: "Inafecto",
    operacion: "Op. inafecta",
    ayuda: "Fuera del IGV: servicios educativos, transferencia de bienes usados por no habituales.",
  },
} as const;

/** Motivos del catálogo 10 que emite el sistema. `afectacion` es la sugerida al agregar un concepto. */
export const MOTIVOS_DEBITO = {
  InteresesMora: {
    codigo: "01",
    nombre: "Intereses por mora",
    ayuda: "El cliente pagó tarde y el contrato fija intereses.",
    afectacion: null,
  },
  AumentoValor: {
    codigo: "02",
    nombre: "Aumento en el valor",
    ayuda: "El precio pactado resultó mayor al facturado.",
    afectacion: "Gravado",
  },
  OtrosConceptos: {
    codigo: "03",
    nombre: "Penalidades / otros conceptos",
    ayuda: "Otro cargo que se suma a la operación original.",
    afectacion: null,
  },
} as const;

/**
 * Un crédito se anota en rojo y entre paréntesis, como en los libros contables:
 * resta del comprobante que modifica.
 */
export const formatoCredito = (monto: number, moneda: string = "PEN") => `(${formatoMonto(monto, moneda)})`;

export const UNIDADES: Record<string, string> = { NIU: "Unidad", ZZ: "Servicio" };

export const TASA_IGV = 0.18;

/** Redondeo comercial a 2 decimales (el punto medio sube), como el backend y SUNAT. */
export const redondear = (valor: number) => Math.round((valor + Number.EPSILON) * 100) / 100;

/**
 * Valor de venta e IGV de una línea, igual que el backend: lo gravado cobra cantidad × precio con IGV y el IGV
 * es la diferencia con el valor, salvo que se aleje un céntimo o más del 18 %; entonces se calcula sobre el valor.
 */
export function montosLinea(
  afectacion: "Gravado" | "Exonerado" | "Inafecto",
  cantidad: number,
  valorUnitario: number,
  precioUnitario: number,
) {
  const valorVenta = redondear(cantidad * valorUnitario);
  if (afectacion !== "Gravado") return { valorVenta, igv: 0 };
  const igvDelPrecio = redondear(redondear(cantidad * precioUnitario) - valorVenta);
  // Se compara en diezmilésimos enteros para no depender de los decimales binarios.
  const desvio = Math.round(Math.abs(igvDelPrecio - valorVenta * TASA_IGV) * 10000);
  return { valorVenta, igv: desvio < 100 ? igvDelPrecio : redondear(valorVenta * TASA_IGV) };
}

/** Fecha de hoy en Perú como "2026-12-05": la que usa SUNAT para los plazos. */
export const hoyEnLima = () =>
  new Intl.DateTimeFormat("en-CA", { timeZone: "America/Lima", year: "numeric", month: "2-digit", day: "2-digit" }).format(
    new Date(),
  );

export const ESTADOS_BAJA: Record<
  "Pendiente" | "EnProceso" | "Aceptada" | "Rechazada" | "Error",
  { etiqueta: string; clase: string }
> = {
  Pendiente: { etiqueta: "Por enviar", clase: "text-pendiente" },
  EnProceso: { etiqueta: "SUNAT la procesa", clase: "text-pendiente" },
  Aceptada: { etiqueta: "Aceptada", clase: "text-aceptado" },
  Rechazada: { etiqueta: "Rechazada", clase: "text-rechazado" },
  Error: { etiqueta: "No se completó", clase: "text-error" },
};

/** Días de `desde` a `hasta`, dos fechas "2026-12-05": negativo si `hasta` ya pasó. */
export const diasEntre = (desde: string, hasta: string) =>
  Math.round(
    (Date.parse(hasta.slice(0, 10)) - Date.parse(desde.slice(0, 10))) /
      86_400_000,
  );

/** Cómo está una cuota que falta cobrar respecto de hoy: "venció hace 3 días", "vence hoy", "vence en 12 días". */
export function plazoCuota(vencimiento: string, hoy: string) {
  const dias = diasEntre(hoy, vencimiento);
  const plural = (n: number) => `${n} ${n === 1 ? "día" : "días"}`;
  if (dias < 0) return { texto: `Venció hace ${plural(-dias)}`, vencida: true };
  if (dias === 0) return { texto: "Vence hoy", vencida: false };
  return { texto: `Vence en ${plural(dias)}`, vencida: false };
}

/** Suma fechas sin pasar por la zona horaria: "2026-12-05" + 30 = "2027-01-04". */
export const sumarDias = (fecha: string, dias: number) =>
  new Date(Date.parse(fecha.slice(0, 10)) + dias * 86_400_000)
    .toISOString()
    .slice(0, 10);
