import "server-only";

/**
 * Cliente de la API de facturación. Solo se usa en el servidor (Server Components,
 * Server Actions y Route Handlers): el navegador nunca habla directo con la API.
 */
export const API_URL = process.env.API_URL ?? "http://localhost:5176";

export type TipoComprobante = "Factura" | "Boleta";
export type TipoDocumento = "SinDocumento" | "Dni" | "Ruc";
export type EstadoSunat = "Pendiente" | "Aceptado" | "Rechazado" | "Error";

export interface Emisor {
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
}

export interface ComprobanteResumen {
  id: number;
  tipo: TipoComprobante;
  numero: string;
  fechaEmision: string;
  cliente: string;
  total: number;
  estado: EstadoSunat;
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
}

export interface ComprobanteDetalle {
  id: number;
  tipo: TipoComprobante;
  numero: string;
  fechaEmision: string;
  moneda: string;
  clienteTipoDocumento: TipoDocumento;
  clienteNumeroDocumento: string;
  clienteRazonSocial: string;
  totalGravado: number;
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

async function pedir<T>(ruta: string, init?: RequestInit): Promise<T> {
  let respuesta: Response;
  try {
    respuesta = await fetch(`${API_URL}${ruta}`, {
      ...init,
      headers: { "Content-Type": "application/json", ...init?.headers },
    });
  } catch {
    throw new ErrorApi(`No se pudo conectar con la API en ${API_URL}. ¿Está corriendo?`, 503);
  }

  if (!respuesta.ok) {
    const problema = await respuesta.json().catch(() => null);
    throw new ErrorApi(problema?.title ?? `La API respondió ${respuesta.status}.`, respuesta.status);
  }
  return respuesta.json() as Promise<T>;
}

export const api = {
  emisor: () => pedir<Emisor>("/api/emisor"),
  series: () => pedir<Serie[]>("/api/series"),
  clientes: () => pedir<Cliente[]>("/api/clientes"),
  productos: () => pedir<Producto[]>("/api/productos"),
  comprobantes: (estado: EstadoSunat | undefined, pagina: number, tamano: number) => {
    const q = new URLSearchParams({ pagina: String(pagina), tamano: String(tamano) });
    if (estado) q.set("estado", estado);
    return pedir<ComprobanteResumen[]>(`/api/comprobantes?${q}`);
  },
  comprobante: (id: number) => pedir<ComprobanteDetalle>(`/api/comprobantes/${id}`),

  emitir: (cuerpo: { serie: string; clienteId: number; items: { productoId: number; cantidad: number }[] }) =>
    pedir<ComprobanteDetalle>("/api/comprobantes", { method: "POST", body: JSON.stringify(cuerpo) }),
  enviar: (id: number) => pedir<ComprobanteDetalle>(`/api/comprobantes/${id}/enviar`, { method: "POST" }),
  crearCliente: (cuerpo: Omit<Cliente, "id">) =>
    pedir<Cliente>("/api/clientes", { method: "POST", body: JSON.stringify(cuerpo) }),
  crearProducto: (cuerpo: { codigo: string; descripcion: string; unidadMedida: string; valorUnitario: number }) =>
    pedir<Producto>("/api/productos", { method: "POST", body: JSON.stringify(cuerpo) }),
};
