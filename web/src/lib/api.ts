import "server-only";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import type { Moneda } from "./formato";
import { COOKIE_SESION, type Rol } from "./token";

/**
 * Cliente de la API de facturación. Solo se usa en el servidor (Server Components,
 * Server Actions y Route Handlers): el navegador nunca habla directo con la API.
 */
export const API_URL = process.env.API_URL ?? "http://localhost:5176";

export type TipoComprobante =
  "Factura" | "Boleta" | "NotaCredito" | "NotaDebito";
/** Catálogo 10 de SUNAT, los motivos de nota de débito que el sistema emite. */
export type MotivoDebito = "InteresesMora" | "AumentoValor" | "OtrosConceptos";
/** Catálogo 07: si la línea lleva IGV. */
export type Afectacion = "Gravado" | "Exonerado" | "Inafecto";
/** Catálogo 09 de SUNAT, los motivos que el sistema emite. */
export type MotivoNota =
  | "AnulacionOperacion"
  | "AnulacionErrorRuc"
  | "DescuentoGlobal"
  | "DescuentoPorItem"
  | "DevolucionTotal"
  | "DevolucionPorItem"
  | "AjusteCuotas";
export type TipoDocumento = "SinDocumento" | "Dni" | "Ruc";
export type EstadoSunat =
  "Pendiente" | "Aceptado" | "Rechazado" | "Error" | "Anulado";
/** Estado de una comunicación de baja: se envía, SUNAT da un ticket y luego responde. */
export type EstadoBaja =
  "Pendiente" | "EnProceso" | "Aceptada" | "Rechazada" | "Error";

/** Cómo se informan a SUNAT las boletas y sus notas: una por una o en el resumen diario. */
export type ModoEnvioBoletas = "Individual" | "ResumenDiario";

export interface Emisor {
  envioBoletas: ModoEnvioBoletas;
  /** Cuenta de detracciones en el Banco de la Nación; sin ella no se emiten facturas con detracción. */
  cuentaDetracciones: string | null;
  ruc: string;
  razonSocial: string;
  nombreComercial: string;
  direccion: string;
  distrito: string;
  provincia: string;
  departamento: string;
}

export interface Serie {
  codigo: string;
  tipo: TipoComprobante;
  ultimoCorrelativo: number;
}

export interface Cliente {
  id: number;
  tipoDocumento: TipoDocumento;
  numeroDocumento: string;
  razonSocial: string;
  direccion: string | null;
}

export interface Producto {
  id: number;
  codigo: string;
  descripcion: string;
  unidadMedida: string;
  valorUnitario: number;
  precioUnitario: number;
  /** PEN o USD: un comprobante solo lleva productos de una moneda. */
  moneda: Moneda;
  /** Solo lo gravado lleva IGV; en lo exonerado o inafecto el precio es el valor. */
  afectacion: Afectacion;
}

export interface ComprobanteResumen {
  id: number;
  tipo: TipoComprobante;
  numero: string;
  fechaEmision: string;
  cliente: string;
  total: number;
  estado: EstadoSunat;
  /** En una nota de crédito: número del comprobante que modifica. */
  referencia: string | null;
  moneda: Moneda;
}

export interface LineaDetalle {
  orden: number;
  codigo: string;
  descripcion: string;
  unidadMedida: string;
  cantidad: number;
  valorUnitario: number;
  precioUnitario: number;
  valorVenta: number;
  igv: number;
  /** Cantidad ya devuelta con notas de crédito vigentes (los descuentos no devuelven unidades). */
  acreditado: number;
  /** Valor de venta (sin IGV) e IGV ya acreditados de la línea, por devoluciones y descuentos. */
  valorAcreditado: number;
  igvAcreditado: number;
  afectacion: Afectacion;
  /** Se entregó gratis: valor de venta e IGV son referenciales y no se cobran. */
  gratuita: boolean;
  /** Catálogo 07: 10, 20 o 30; si es gratuita, 15, 21 o 31. */
  codigoAfectacion: string;
}

export interface DatosNota {
  referenciaId: number;
  referenciaTipo: TipoComprobante;
  referenciaNumero: string;
  referenciaFecha: string;
  /** Nombre del motivo: un MotivoNota en crédito, un MotivoDebito en débito. */
  motivo: string;
  motivoCodigo: string;
  motivoDescripcion: string;
  sustento: string;
}

export interface NotaVinculada {
  id: number;
  tipo: TipoComprobante;
  numero: string;
  fechaEmision: string;
  motivo: string;
  motivoDescripcion: string;
  total: number;
  estado: EstadoSunat;
}

export interface ComprobanteDetalle {
  id: number;
  tipo: TipoComprobante;
  numero: string;
  fechaEmision: string;
  moneda: Moneda;
  clienteTipoDocumento: TipoDocumento;
  clienteNumeroDocumento: string;
  clienteRazonSocial: string;
  totalGravado: number;
  totalExonerado: number;
  totalInafecto: number;
  totalIgv: number;
  total: number;
  estado: EstadoSunat;
  hashFirma: string | null;
  sunat: {
    codigo: string | null;
    descripcion: string | null;
    observaciones: string[];
    tieneCdr: boolean;
    intentos: number;
    proximoIntento: string | null;
    fechaRespuesta: string | null;
  };
  lineas: LineaDetalle[];
  /** Solo en notas de crédito y débito. */
  nota: DatosNota | null;
  /** En facturas y boletas: sus notas de crédito y débito. */
  notas: NotaVinculada[];
  /** Último día para darlo de baja: siete días calendario desde la emisión. */
  fechaLimiteBaja: string;
  /** Hay una comunicación de baja que SUNAT aún no resuelve. */
  bajaEnCurso: boolean;
  /** Comunicaciones de baja, la más reciente primero. */
  bajas: BajaDetalle[];
  /** Se informa en el resumen diario de su fecha, no por su cuenta. */
  porResumen: boolean;
  /** Va en un resumen diario que SUNAT aún no resuelve. */
  resumenEnCurso: boolean;
  /** Resúmenes diarios que lo informaron o intentaron, el más reciente primero. */
  resumenes: {
    id: number;
    identificador: string;
    fecha: string;
    estado: EstadoBaja;
  }[];
  /** Solo en facturas sujetas a detracción. El monto va en soles. */
  detraccion: {
    codigo: string;
    descripcion: string;
    porcentaje: number;
    monto: number;
    cuenta: string;
  } | null;
  formaPago: FormaPago;
  /** Lo que el cliente debe pagar a la empresa: el total menos la detracción. En un ajuste, lo que suman sus cuotas. */
  montoPendiente: number;
  /** Lo que falta cobrar: sin lo cobrado ni lo que cubren las notas de crédito. */
  porCobrar: number;
  /**
   * En una factura al crédito, su cronograma vigente: las cuotas que rigen (de la factura o del último ajuste) y,
   * antes, las cobradas de cronogramas anteriores. En un ajuste (motivo 13), las cuotas que informa.
   */
  cuotas: Cuota[];
  /** En dólares: el tipo de cambio venta con que se emitió. */
  tipoCambio: number | null;
  /** Valor referencial de lo entregado gratis (sin IGV) y el IGV que le correspondería: no entran en el total. */
  totalGratuito: number;
  igvGratuito: number;
}

export type FormaPago = "Contado" | "Credito";

/** Cuota de una factura al crédito. El cobro solo lo lleva el sistema: SUNAT no se entera. */
export interface Cuota {
  /** La factura o el ajuste que fijó la cuota: su cobro se registra ahí. */
  comprobanteId: number;
  documento: string;
  numero: number;
  monto: number;
  vencimiento: string;
  fechaCobro: string | null;
  /** Cero si se cobró o si una nota de crédito la cubrió. */
  porCobrar: number;
}

/** Tipo de cambio del dólar en soles. */
export interface TipoCambio {
  /** La del tipo de cambio; si es anterior a `vigente`, es el último publicado. */
  fecha: string;
  compra: number;
  venta: number;
  origen: "Sunat" | "Manual";
  /** La fecha consultada. */
  vigente: string;
}

/** Servicio sujeto a detracción (Anexo 3 del SPOT, catálogo 54). */
export interface ServicioDetraccion {
  codigo: string;
  descripcion: string;
  porcentaje: number;
}

/** Resumen diario (RC-AAAAMMDD-N) que informa boletas y notas de una fecha de emisión. */
export interface ResumenDetalle {
  id: number;
  identificador: string;
  /** Fecha en que se generó. */
  fecha: string;
  /** Fecha de emisión de los comprobantes que informa. */
  fechaEmision: string;
  estado: EstadoBaja;
  ticket: string | null;
  codigo: string | null;
  descripcion: string | null;
  observaciones: string[];
  tieneCdr: boolean;
  intentos: number;
  proximoIntento: string | null;
  fechaRespuesta: string | null;
  lineas: {
    orden: number;
    comprobanteId: number;
    tipo: TipoComprobante;
    numero: string;
    moneda: Moneda;
    total: number;
  }[];
}

export interface ResumenFila {
  id: number;
  identificador: string;
  fecha: string;
  fechaEmision: string;
  estado: EstadoBaja;
  comprobantes: number;
  codigo: string | null;
  descripcion: string | null;
}

/** Boletas y notas de una fecha que aún no se informan. */
export interface FechaPorInformar {
  fechaEmision: string;
  pendientes: number;
  /** Su resumen no se completó: se pueden volver a informar. */
  enError: number;
  /** Último día para informarlas. */
  fechaLimite: string;
  totales: { moneda: Moneda; total: number }[];
}

/** Ventas netas de un periodo: las notas de crédito restan; sin rechazados ni dados de baja. */
export interface PeriodoVentas {
  comprobantes: number;
  porMoneda: { moneda: Moneda; total: number; igv: number }[];
  /** Todo en soles: lo vendido en dólares, al tipo de cambio de cada comprobante. */
  enSoles: number;
  /** Comprobantes en dólares sin tipo de cambio, que quedan fuera de `enSoles`. */
  sinTipoCambio: number;
}

export interface PanelVentas {
  hoy: string;
  dia: PeriodoVentas;
  mes: PeriodoVentas;
  /** Los últimos 30 días, del más antiguo a hoy, incluidos los días sin ventas. */
  ultimosDias: {
    fecha: string;
    totales: { moneda: Moneda; total: number }[];
  }[];
  atencion: {
    rechazados: number;
    conError: number;
    /** Por enviar uno por uno. */
    pendientes: number;
    boletasPorInformar: number;
    plazoMasProximo: string | null;
  };
  porCobrar: {
    porMoneda: {
      moneda: Moneda;
      pendiente: number;
      cuotas: number;
      vencido: number;
      cuotasVencidas: number;
    }[];
    /** Vencidas y por vencer en 30 días, la más antigua primero (hasta 8). */
    proximas: CuotaPorCobrar[];
  };
}

export interface CuotaPorCobrar {
  comprobanteId: number;
  numero: string;
  cliente: string;
  cuota: number;
  totalCuotas: number;
  moneda: Moneda;
  monto: number;
  vencimiento: string;
}

/** Baja de un comprobante: comunicación de baja (RA-AAAAMMDD-N) o resumen diario (RC-AAAAMMDD-N). */
export interface BajaDetalle {
  id: number;
  /** Comunicación de baja (RA) para facturas y sus notas; resumen diario (RC) para boletas y sus notas. */
  medio: "ComunicacionBaja" | "ResumenDiario";
  identificador: string;
  fecha: string;
  comprobanteId: number;
  comprobanteNumero: string;
  motivo: string;
  estado: EstadoBaja;
  ticket: string | null;
  codigo: string | null;
  descripcion: string | null;
  observaciones: string[];
  tieneCdr: boolean;
  intentos: number;
  proximoIntento: string | null;
  fechaRespuesta: string | null;
}

/** Error que la API devolvió con un motivo legible (ProblemDetails.title). */
export class ErrorApi extends Error {
  constructor(
    message: string,
    public readonly status: number,
  ) {
    super(message);
  }
}

/** Cabecera Authorization con el token guardado en la cookie de sesión. */
export async function autorizacion(): Promise<Record<string, string>> {
  const token = (await cookies()).get(COOKIE_SESION)?.value;
  return token ? { Authorization: `Bearer ${token}` } : {};
}

async function pedir<T>(
  ruta: string,
  opciones: RequestInit & { anonimo?: boolean } = {},
): Promise<T> {
  const { anonimo, ...init } = opciones;
  let respuesta: Response;
  try {
    respuesta = await fetch(`${API_URL}${ruta}`, {
      ...init,
      headers: {
        "Content-Type": "application/json",
        ...(anonimo ? {} : await autorizacion()),
        ...init.headers,
      },
    });
  } catch {
    throw new ErrorApi(
      `No se pudo conectar con la API en ${API_URL}. ¿Está corriendo?`,
      503,
    );
  }

  // La sesión venció, se cerró desde otro lado o la cuenta se desactivó: a ingresar de nuevo.
  if (respuesta.status === 401 && !anonimo) redirect("/ingresar?vencida=1");

  if (!respuesta.ok) {
    const problema = await respuesta.json().catch(() => null);
    const porDefecto =
      respuesta.status === 403
        ? "Tu usuario no tiene permiso para esta acción."
        : respuesta.status === 429
          ? "Demasiados intentos seguidos. Espera un minuto y vuelve a intentar."
          : `La API respondió ${respuesta.status}.`;
    throw new ErrorApi(problema?.title ?? porDefecto, respuesta.status);
  }
  return respuesta.status === 204
    ? (undefined as T)
    : (respuesta.json() as Promise<T>);
}

export interface Usuario {
  id: number;
  nombre: string;
  correo: string;
  rol: Rol;
  activo: boolean;
  ultimoIngreso: string | null;
}

export interface Sesion {
  token: string;
  expira: string;
  usuario: Usuario;
}

export const api = {
  // Los datos del emisor salen impresos en cada comprobante: la API los da sin sesión.
  emisor: () => pedir<Emisor>("/api/emisor", { anonimo: true }),
  ingresar: (correo: string, clave: string) =>
    pedir<Sesion>("/api/auth/ingresar", {
      method: "POST",
      body: JSON.stringify({ correo, clave }),
      anonimo: true,
    }),
  cambiarClave: (claveActual: string, claveNueva: string) =>
    pedir<Sesion>("/api/auth/clave", {
      method: "POST",
      body: JSON.stringify({ claveActual, claveNueva }),
    }),
  usuarios: () => pedir<Usuario[]>("/api/usuarios"),
  crearUsuario: (cuerpo: {
    nombre: string;
    correo: string;
    rol: Rol;
    clave: string;
  }) =>
    pedir<Usuario>("/api/usuarios", {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
  cambiarEstadoUsuario: (id: number, activo: boolean) =>
    pedir<Usuario>(`/api/usuarios/${id}/estado`, {
      method: "PUT",
      body: JSON.stringify({ activo }),
    }),

  series: () => pedir<Serie[]>("/api/series"),
  clientes: () => pedir<Cliente[]>("/api/clientes"),
  productos: () => pedir<Producto[]>("/api/productos"),
  comprobantes: (
    estado: EstadoSunat | undefined,
    pagina: number,
    tamano: number,
  ) => {
    const q = new URLSearchParams({
      pagina: String(pagina),
      tamano: String(tamano),
    });
    if (estado) q.set("estado", estado);
    return pedir<ComprobanteResumen[]>(`/api/comprobantes?${q}`);
  },
  comprobante: (id: number) =>
    pedir<ComprobanteDetalle>(`/api/comprobantes/${id}`),

  emitir: (cuerpo: {
    serie: string;
    clienteId: number;
    items: { productoId: number; cantidad: number; gratuita?: boolean }[];
    /** Código del servicio sujeto a detracción. */
    detraccion?: string;
    /** Al crédito: las cuotas suman el total menos la detracción. Sin cuotas, al contado. */
    cuotas?: { monto: number; vencimiento: string }[];
  }) =>
    pedir<ComprobanteDetalle>("/api/comprobantes", {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
  emitirNota: (
    id: number,
    cuerpo: {
      motivo: MotivoNota;
      sustento: string;
      items?: { orden: number; cantidad: number }[];
      /** Descuento global: importe con IGV. */
      importe?: number;
      /** Descuento por ítem: línea del original e importe con IGV. */
      descuentos?: { orden: number; importe: number }[];
      /** Ajuste de cuotas: el nuevo cronograma de lo que falta cobrar. */
      cuotas?: { monto: number; vencimiento: string }[];
    },
  ) =>
    pedir<ComprobanteDetalle>(`/api/comprobantes/${id}/notas-credito`, {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
  emitirNotaDebito: (
    id: number,
    cuerpo: {
      motivo: MotivoDebito;
      sustento: string;
      conceptos: {
        descripcion: string;
        cantidad: number;
        valorUnitario: number;
        afectacion: Afectacion;
      }[];
    },
  ) =>
    pedir<ComprobanteDetalle>(`/api/comprobantes/${id}/notas-debito`, {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
  enviar: (id: number) =>
    pedir<ComprobanteDetalle>(`/api/comprobantes/${id}/enviar`, {
      method: "POST",
    }),
  consultarCdr: (id: number) =>
    pedir<{
      actualizado: boolean;
      codigo: string | null;
      mensaje: string;
      comprobante: ComprobanteDetalle;
    }>(`/api/comprobantes/${id}/consultar-cdr`, { method: "POST" }),
  darDeBaja: (id: number, motivo: string) =>
    pedir<BajaDetalle>(`/api/comprobantes/${id}/baja`, {
      method: "POST",
      body: JSON.stringify({ motivo }),
    }),
  procesarBaja: (id: number) =>
    pedir<BajaDetalle>(`/api/bajas/${id}/procesar`, { method: "POST" }),
  cobrarCuota: (id: number, numero: number) =>
    pedir<ComprobanteDetalle>(
      `/api/comprobantes/${id}/cuotas/${numero}/cobro`,
      {
        method: "POST",
        body: "{}",
      },
    ),
  anularCobroCuota: (id: number, numero: number) =>
    pedir<ComprobanteDetalle>(
      `/api/comprobantes/${id}/cuotas/${numero}/cobro`,
      {
        method: "DELETE",
      },
    ),
  /** El que rige hoy; null si no hay ninguno registrado ni SUNAT respondió. */
  tipoCambio: () =>
    pedir<TipoCambio>("/api/tipo-cambio").catch((e) => {
      if (e instanceof ErrorApi && e.status === 404) return null;
      throw e;
    }),
  registrarTipoCambio: (cuerpo: {
    fecha: string;
    compra: number;
    venta: number;
  }) =>
    pedir<TipoCambio>("/api/tipo-cambio", {
      method: "PUT",
      body: JSON.stringify(cuerpo),
    }),
  detracciones: () => pedir<ServicioDetraccion[]>("/api/detracciones"),
  cambiarCuentaDetracciones: (cuenta: string) =>
    pedir<Emisor>("/api/emisor/cuenta-detracciones", {
      method: "PUT",
      body: JSON.stringify({ cuenta }),
    }),
  cambiarEnvioBoletas: (modo: ModoEnvioBoletas) =>
    pedir<Emisor>("/api/emisor/envio-boletas", {
      method: "PUT",
      body: JSON.stringify({ modo }),
    }),
  resumenes: (pagina: number, tamano: number) =>
    pedir<ResumenFila[]>(`/api/resumenes?pagina=${pagina}&tamano=${tamano}`),
  porInformar: () => pedir<FechaPorInformar[]>("/api/resumenes/por-informar"),
  panel: () => pedir<PanelVentas>("/api/panel"),
  resumen: (id: number) => pedir<ResumenDetalle>(`/api/resumenes/${id}`),
  informarResumen: (fechaEmision: string) =>
    pedir<ResumenDetalle>("/api/resumenes", {
      method: "POST",
      body: JSON.stringify({ fechaEmision }),
    }),
  procesarResumen: (id: number) =>
    pedir<ResumenDetalle>(`/api/resumenes/${id}/procesar`, { method: "POST" }),
  crearCliente: (cuerpo: Omit<Cliente, "id">) =>
    pedir<Cliente>("/api/clientes", {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
  crearProducto: (cuerpo: {
    codigo: string;
    descripcion: string;
    unidadMedida: string;
    valorUnitario: number;
    moneda: Moneda;
    afectacion: Afectacion;
  }) =>
    pedir<Producto>("/api/productos", {
      method: "POST",
      body: JSON.stringify(cuerpo),
    }),
};
