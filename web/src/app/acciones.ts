"use server";

import { refresh } from "next/cache";
import { redirect, unstable_rethrow } from "next/navigation";
import {
  type Afectacion,
  api,
  ErrorApi,
  type ModoEnvioBoletas,
  type MotivoDebito,
  type MotivoNota,
  type TipoDocumento,
} from "@/lib/api";
import { borrarSesion, guardarSesion } from "@/lib/sesion";
import { destinoSeguro, type Rol } from "@/lib/token";

/**
 * Server Actions: el navegador llama a estas funciones y ellas llaman a la API.
 * Devuelven { error } con el motivo que dio la API para mostrarlo en el formulario.
 * Cada llamada lleva el token de la cookie de sesión; la API decide si se permite.
 */
export type Resultado =
  { error?: string; ok?: string; valores?: Record<string, string> } | undefined;

/** Valores enviados, para devolverlos al formulario si hubo error (React lo limpia tras la acción). */
const valoresDe = (datos: FormData) =>
  Object.fromEntries(
    [...datos.entries()]
      .filter(([k]) => !k.startsWith("$"))
      .map(([k, v]) => [k, String(v)]),
  );

const motivo = (e: unknown) => {
  // Deja pasar las redirecciones de Next.js (por ejemplo, a /ingresar si venció la sesión).
  unstable_rethrow(e);
  return e instanceof ErrorApi ? e.message : "Ocurrió un error inesperado.";
};

const texto = (datos: FormData, campo: string) =>
  String(datos.get(campo) ?? "");

export async function ingresar(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  try {
    await guardarSesion(
      await api.ingresar(texto(datos, "correo"), texto(datos, "clave")),
    );
  } catch (e) {
    // La contraseña nunca vuelve al formulario.
    return { error: motivo(e), valores: { correo: texto(datos, "correo") } };
  }
  redirect(destinoSeguro(datos.get("desde")));
}

export async function salir() {
  await borrarSesion();
  redirect("/ingresar");
}

export async function cambiarClave(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  if (texto(datos, "claveNueva") !== texto(datos, "confirmacion"))
    return { error: "La nueva contraseña y su confirmación no coinciden." };
  try {
    // La API devuelve un token nuevo: las otras sesiones se cierran, esta sigue.
    await guardarSesion(
      await api.cambiarClave(
        texto(datos, "claveActual"),
        texto(datos, "claveNueva"),
      ),
    );
    return {
      ok: "Contraseña cambiada. Se cerraron tus sesiones en otros equipos.",
    };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function crearUsuario(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  try {
    const u = await api.crearUsuario({
      nombre: texto(datos, "nombre"),
      correo: texto(datos, "correo"),
      rol: texto(datos, "rol") as Rol,
      clave: texto(datos, "clave"),
    });
    refresh();
    return {
      ok: `Usuario ${u.correo} creado. Comparte la contraseña inicial por un medio seguro.`,
    };
  } catch (e) {
    // La contraseña inicial no vuelve al formulario.
    const valores = valoresDe(datos);
    delete valores.clave;
    return { error: motivo(e), valores };
  }
}

export async function cambiarEstadoUsuario(
  id: number,
  activo: boolean,
): Promise<Resultado> {
  try {
    await api.cambiarEstadoUsuario(id, activo);
    refresh();
    return { ok: activo ? "Usuario activado." : "Usuario desactivado." };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function enviarComprobante(id: number): Promise<Resultado> {
  try {
    const c = await api.enviar(id);
    refresh();
    if (c.estado === "Pendiente")
      return {
        error: `SUNAT no respondió: ${c.sunat.descripcion ?? "sin detalle"}. Se reintentará automáticamente.`,
      };
    return { ok: c.sunat.descripcion ?? `Estado: ${c.estado}` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function cobrarCuota(
  id: number,
  numero: number,
): Promise<Resultado> {
  try {
    await api.cobrarCuota(id, numero);
    refresh();
    return { ok: `Cuota ${numero} cobrada.` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function anularCobroCuota(
  id: number,
  numero: number,
): Promise<Resultado> {
  try {
    await api.anularCobroCuota(id, numero);
    refresh();
    return { ok: `La cuota ${numero} vuelve a estar por cobrar.` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function consultarCdr(id: number): Promise<Resultado> {
  try {
    const r = await api.consultarCdr(id);
    refresh();
    if (r.actualizado)
      return { ok: `SUNAT tenía el CDR. Estado: ${r.comprobante.estado}.` };
    return {
      error: `SUNAT no devolvió el CDR${r.codigo ? ` (${r.codigo})` : ""}: ${r.mensaje}`,
    };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export interface SolicitudEmision {
  serie: string;
  clienteId: number;
  /** `gratuita`: se entrega gratis, como bonificación. */
  items: { productoId: number; cantidad: number; gratuita?: boolean }[];
  /** Código del servicio sujeto a detracción, si la factura lo está. */
  detraccion?: string;
  /** Al crédito; sin cuotas, al contado. */
  cuotas?: { monto: number; vencimiento: string }[];
  enviarAhora: boolean;
}

export async function emitirComprobante(
  solicitud: SolicitudEmision,
): Promise<Resultado> {
  let id: number;
  try {
    const c = await api.emitir({
      serie: solicitud.serie,
      clienteId: solicitud.clienteId,
      items: solicitud.items,
      detraccion: solicitud.detraccion,
      cuotas: solicitud.cuotas,
    });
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

export interface SolicitudNota {
  comprobanteId: number;
  motivo: MotivoNota;
  sustento: string;
  items: { orden: number; cantidad: number }[];
  importe?: number;
  descuentos?: { orden: number; importe: number }[];
  cuotas?: { monto: number; vencimiento: string }[];
  enviarAhora: boolean;
}

export async function emitirNotaCredito(
  solicitud: SolicitudNota,
): Promise<Resultado> {
  let id: number;
  try {
    const n = await api.emitirNota(solicitud.comprobanteId, {
      motivo: solicitud.motivo,
      sustento: solicitud.sustento,
      items:
        solicitud.motivo === "DevolucionPorItem" ? solicitud.items : undefined,
      importe:
        solicitud.motivo === "DescuentoGlobal" ? solicitud.importe : undefined,
      descuentos:
        solicitud.motivo === "DescuentoPorItem"
          ? solicitud.descuentos
          : undefined,
      cuotas:
        solicitud.motivo === "AjusteCuotas" ? solicitud.cuotas : undefined,
    });
    id = n.id;
  } catch (e) {
    return { error: motivo(e) };
  }

  if (solicitud.enviarAhora) await api.enviar(id).catch(() => undefined);
  redirect(`/comprobantes/${id}`);
}

export interface SolicitudNotaDebito {
  comprobanteId: number;
  motivo: MotivoDebito;
  sustento: string;
  conceptos: {
    descripcion: string;
    cantidad: number;
    valorUnitario: number;
    afectacion: Afectacion;
  }[];
  enviarAhora: boolean;
}

export async function emitirNotaDebito(
  solicitud: SolicitudNotaDebito,
): Promise<Resultado> {
  let id: number;
  try {
    const { motivo: m, sustento, conceptos } = solicitud;
    id = (
      await api.emitirNotaDebito(solicitud.comprobanteId, {
        motivo: m,
        sustento,
        conceptos,
      })
    ).id;
  } catch (e) {
    return { error: motivo(e) };
  }

  if (solicitud.enviarAhora) await api.enviar(id).catch(() => undefined);
  redirect(`/comprobantes/${id}`);
}

/** Comunica la baja a SUNAT y vuelve al comprobante, donde se ve la respuesta. */
export async function darDeBaja(
  comprobanteId: number,
  motivoBaja: string,
): Promise<Resultado> {
  try {
    await api.darDeBaja(comprobanteId, motivoBaja);
  } catch (e) {
    return { error: motivo(e) };
  }
  redirect(`/comprobantes/${comprobanteId}`);
}

/** Envía la comunicación pendiente o pregunta a SUNAT por su ticket. */
export async function procesarBaja(id: number): Promise<Resultado> {
  try {
    const b = await api.procesarBaja(id);
    refresh();
    return b.estado === "EnProceso"
      ? {
          ok: "SUNAT todavía la está procesando. Vuelve a consultar en un momento.",
        }
      : { ok: `Comunicación ${b.identificador}: ${b.descripcion ?? b.estado}` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

/** Informa a SUNAT las boletas pendientes de esa fecha en un resumen diario y abre el resumen. */
export async function informarResumen(
  fechaEmision: string,
): Promise<Resultado> {
  let id: number;
  try {
    id = (await api.informarResumen(fechaEmision)).id;
  } catch (e) {
    return { error: motivo(e) };
  }
  redirect(`/resumenes/${id}`);
}

/** Envía el resumen que quedó pendiente, o pregunta a SUNAT por su ticket. */
export async function procesarResumen(id: number): Promise<Resultado> {
  try {
    const r = await api.procesarResumen(id);
    refresh();
    return r.estado === "EnProceso"
      ? {
          ok: "SUNAT todavía lo está procesando. Vuelve a consultar en un momento.",
        }
      : { ok: `Resumen ${r.identificador}: ${r.descripcion ?? r.estado}` };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function cambiarCuentaDetracciones(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  const cuenta = String(datos.get("cuenta") ?? "").trim();
  try {
    await api.cambiarCuentaDetracciones(cuenta);
    refresh();
    return {
      ok: cuenta
        ? "Listo. Las facturas con detracción llevarán esta cuenta."
        : "Listo. Sin cuenta registrada no se pueden emitir facturas con detracción.",
    };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function registrarTipoCambio(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  const fecha = String(datos.get("fecha") ?? "");
  const compra = Number(String(datos.get("compra") ?? "").replace(",", "."));
  const venta = Number(String(datos.get("venta") ?? "").replace(",", "."));
  if (!fecha || !(compra > 0) || !(venta > 0))
    return {
      error: "Escribe la fecha y los tipos de cambio de compra y de venta.",
      valores: valoresDe(datos),
    };
  try {
    const t = await api.registrarTipoCambio({ fecha, compra, venta });
    refresh();
    return {
      ok: `Listo. El tipo de cambio del ${t.fecha.split("-").reverse().join("/")} queda en ${t.venta.toFixed(3)} (venta).`,
    };
  } catch (e) {
    return { error: motivo(e), valores: valoresDe(datos) };
  }
}

export async function cambiarEnvioBoletas(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  const modo: ModoEnvioBoletas =
    datos.get("modo") === "ResumenDiario" ? "ResumenDiario" : "Individual";
  try {
    await api.cambiarEnvioBoletas(modo);
    refresh();
    return {
      ok:
        modo === "ResumenDiario"
          ? "Listo. Las boletas que emitas desde ahora van en el resumen diario."
          : "Listo. Las boletas que emitas desde ahora se envían una por una.",
    };
  } catch (e) {
    return { error: motivo(e) };
  }
}

export async function crearCliente(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  const tipoDocumento = String(datos.get("tipoDocumento")) as TipoDocumento;
  try {
    const c = await api.crearCliente({
      tipoDocumento,
      numeroDocumento:
        tipoDocumento === "SinDocumento"
          ? ""
          : String(datos.get("numeroDocumento") ?? ""),
      razonSocial: String(datos.get("razonSocial") ?? ""),
      direccion: String(datos.get("direccion") ?? "") || null,
    });
    refresh();
    return { ok: `Cliente ${c.razonSocial} registrado.` };
  } catch (e) {
    return { error: motivo(e), valores: valoresDe(datos) };
  }
}

export async function crearProducto(
  _: Resultado,
  datos: FormData,
): Promise<Resultado> {
  const valorUnitario = Number(
    String(datos.get("valorUnitario") ?? "").replace(",", "."),
  );
  if (!Number.isFinite(valorUnitario) || valorUnitario <= 0)
    return {
      error: "El valor unitario debe ser un número mayor que cero.",
      valores: valoresDe(datos),
    };
  try {
    const p = await api.crearProducto({
      codigo: String(datos.get("codigo") ?? ""),
      descripcion: String(datos.get("descripcion") ?? ""),
      unidadMedida: String(datos.get("unidadMedida") ?? "NIU"),
      valorUnitario,
      moneda: datos.get("moneda") === "USD" ? "USD" : "PEN",
      afectacion:
        datos.get("afectacion") === "Exonerado"
          ? "Exonerado"
          : datos.get("afectacion") === "Inafecto"
            ? "Inafecto"
            : "Gravado",
    });
    refresh();
    return { ok: `Producto ${p.codigo} registrado.` };
  } catch (e) {
    return { error: motivo(e), valores: valoresDe(datos) };
  }
}
