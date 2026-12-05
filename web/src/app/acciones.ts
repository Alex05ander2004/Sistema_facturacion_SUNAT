"use server";

import { refresh } from "next/cache";
import { redirect } from "next/navigation";
import { api, ErrorApi, type TipoDocumento } from "@/lib/api";

/**
 * Server Actions: el navegador llama a estas funciones y ellas llaman a la API.
 * Devuelven { error } con el motivo que dio la API para mostrarlo en el formulario.
 *
 * Ojo: hoy ni la API ni esta web tienen inicio de sesión. Antes de exponerlas fuera de
 * una red de confianza hay que agregar autenticación aquí y en la API.
 */
export type Resultado = { error?: string; ok?: string; valores?: Record<string, string> } | undefined;

/** Valores enviados, para devolverlos al formulario si hubo error (React lo limpia tras la acción). */
const valoresDe = (datos: FormData) =>
  Object.fromEntries([...datos.entries()].filter(([k]) => !k.startsWith("$")).map(([k, v]) => [k, String(v)]));

const motivo = (e: unknown) => (e instanceof ErrorApi ? e.message : "Ocurrió un error inesperado.");

export async function enviarComprobante(id: number): Promise<Resultado> {
  try {
    const c = await api.enviar(id);
    refresh();
    if (c.estado === "Pendiente")
      return { error: `SUNAT no respondió: ${c.sunat.descripcion ?? "sin detalle"}. Se reintentará automáticamente.` };
    return { ok: c.sunat.descripcion ?? `Estado: ${c.estado}` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export interface SolicitudEmision {
  serie: string;
  clienteId: number;
  items: { productoId: number; cantidad: number }[];
  enviarAhora: boolean;
}

export async function emitirComprobante(solicitud: SolicitudEmision): Promise<Resultado> {
  let id: number;
  try {
    const c = await api.emitir({ serie: solicitud.serie, clienteId: solicitud.clienteId, items: solicitud.items });
    id = c.id;
  } catch (e) {
    return { error: motivo(e) };
  }

  if (solicitud.enviarAhora) {
    // Si SUNAT no responde, el comprobante ya está emitido y el envío automático lo reintentará.
    await api.enviar(id).catch(() => undefined);
  }
  redirect(`/comprobantes/${id}`);
}

export async function crearCliente(_: Resultado, datos: FormData): Promise<Resultado> {
  const tipoDocumento = String(datos.get("tipoDocumento")) as TipoDocumento;
  try {
    const c = await api.crearCliente({
      tipoDocumento,
      numeroDocumento: tipoDocumento === "SinDocumento" ? "" : String(datos.get("numeroDocumento") ?? ""),
      razonSocial: String(datos.get("razonSocial") ?? ""),
      direccion: String(datos.get("direccion") ?? "") || null,
    });
    refresh();
    return { ok: `Cliente ${c.razonSocial} registrado.` };
  } catch (e) {
    return { error: motivo(e), valores: valoresDe(datos) };
  }
}

export async function crearProducto(_: Resultado, datos: FormData): Promise<Resultado> {
  const valorUnitario = Number(String(datos.get("valorUnitario") ?? "").replace(",", "."));
  if (!Number.isFinite(valorUnitario) || valorUnitario <= 0)
    return { error: "El valor unitario debe ser un número mayor que cero.", valores: valoresDe(datos) };
  try {
    const p = await api.crearProducto({
      codigo: String(datos.get("codigo") ?? ""),
      descripcion: String(datos.get("descripcion") ?? ""),
      unidadMedida: String(datos.get("unidadMedida") ?? "NIU"),
      valorUnitario,
    });
    refresh();
    return { ok: `Producto ${p.codigo} registrado.` };
  } catch (e) {
    return { error: motivo(e), valores: valoresDe(datos) };
  }
}
