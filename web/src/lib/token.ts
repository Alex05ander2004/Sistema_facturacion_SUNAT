/**
 * Lectura del token de sesión sin verificar su firma. Sirve para decidir rápido si hay sesión
 * (proxy) y para mostrar el nombre del usuario. Quien de verdad verifica el token es la API,
 * en cada pedido: un token falsificado aquí solo consigue ver la pantalla de ingreso.
 */
export const COOKIE_SESION = "sesion";

export type Rol = "Operador" | "Administrador" | "Consulta";

export interface DatosToken {
  id: number;
  nombre: string;
  correo: string;
  rol: Rol;
  /** Vencimiento en segundos desde 1970. */
  exp: number;
}

export function leerToken(token: string | undefined): DatosToken | null {
  const partes = token?.split(".");
  if (!partes || partes.length !== 3) return null;
  try {
    const json = JSON.parse(atob(partes[1].replace(/-/g, "+").replace(/_/g, "/")));
    const datos: DatosToken = { id: Number(json.sub), nombre: json.name, correo: json.email, rol: json.rol, exp: json.exp };
    return datos.exp * 1000 > Date.now() ? datos : null;
  } catch {
    return null;
  }
}

/** Solo rutas internas: evita que ?desde= mande al usuario a otro sitio después de ingresar. */
export function destinoSeguro(desde: unknown): string {
  return typeof desde === "string" && /^\/(?![/\\])/.test(desde) ? desde : "/";
}
