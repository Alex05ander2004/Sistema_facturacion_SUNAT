/** Formatos y textos compartidos por servidor y cliente. */

export type Estado = "Pendiente" | "Aceptado" | "Rechazado" | "Error";

const soles = new Intl.NumberFormat("es-PE", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export const formatoSoles = (monto: number) => `S/ ${soles.format(monto)}`;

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
} as const;

/** Motivos del catálogo 09 que emite el sistema, con su código SUNAT. */
export const MOTIVOS_NOTA = {
  AnulacionOperacion: {
    codigo: "01",
    nombre: "Anulación de la operación",
    ayuda: "La venta no se realizó o se deshizo por completo.",
    total: true,
  },
  AnulacionErrorRuc: {
    codigo: "02",
    nombre: "Anulación por error en el RUC",
    ayuda: "Se facturó a un RUC equivocado. Luego emite la factura correcta.",
    total: true,
  },
  DevolucionTotal: {
    codigo: "06",
    nombre: "Devolución total",
    ayuda: "El cliente devolvió todo lo comprado.",
    total: true,
  },
  DevolucionPorItem: {
    codigo: "07",
    nombre: "Devolución por ítem",
    ayuda: "El cliente devolvió parte: eliges qué y cuánto.",
    total: false,
  },
} as const;

/**
 * Un crédito se anota en rojo y entre paréntesis, como en los libros contables:
 * resta del comprobante que modifica.
 */
export const formatoCredito = (monto: number) => `(${formatoSoles(monto)})`;

export const UNIDADES: Record<string, string> = { NIU: "Unidad", ZZ: "Servicio" };

export const TASA_IGV = 0.18;

/** Redondeo comercial a 2 decimales (el punto medio sube), como el backend y SUNAT. */
export const redondear = (valor: number) => Math.round((valor + Number.EPSILON) * 100) / 100;
