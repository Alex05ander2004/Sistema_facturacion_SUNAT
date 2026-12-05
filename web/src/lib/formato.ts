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

export const UNIDADES: Record<string, string> = { NIU: "Unidad", ZZ: "Servicio" };

export const TASA_IGV = 0.18;

/** Redondeo comercial a 2 decimales (el punto medio sube), como el backend y SUNAT. */
export const redondear = (valor: number) => Math.round((valor + Number.EPSILON) * 100) / 100;
