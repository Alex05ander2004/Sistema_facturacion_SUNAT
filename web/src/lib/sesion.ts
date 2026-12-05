import "server-only";
import { cookies } from "next/headers";
import { connection } from "next/server";
import type { Sesion } from "./api";
import { COOKIE_SESION, leerToken } from "./token";

/**
 * El token vive en una cookie httpOnly: el JavaScript del navegador no puede leerlo,
 * así que un script inyectado no puede robar la sesión. SameSite=Lax y la verificación
 * de origen de las Server Actions cubren los envíos desde otros sitios.
 */
export async function guardarSesion(s: Sesion) {
  (await cookies()).set(COOKIE_SESION, s.token, {
    httpOnly: true,
    sameSite: "lax",
    // En producción la web va detrás de HTTPS; en desarrollo se usa http://localhost.
    secure: process.env.NODE_ENV === "production" && process.env.COOKIE_INSEGURA !== "1",
    path: "/",
    expires: new Date(s.expira),
  });
}

export async function borrarSesion() {
  (await cookies()).delete(COOKIE_SESION);
}

/** Usuario de la sesión, leído del token (la API ya lo validó al emitirlo y lo valida en cada pedido). */
export async function usuarioActual() {
  const token = (await cookies()).get(COOKIE_SESION)?.value;
  // leerToken mira la hora para descartar tokens vencidos: solo en tiempo de pedido.
  await connection();
  return leerToken(token);
}
