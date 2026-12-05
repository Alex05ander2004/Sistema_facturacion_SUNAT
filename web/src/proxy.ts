import { NextResponse, type NextRequest } from "next/server";
import { COOKIE_SESION, leerToken } from "@/lib/token";

/**
 * Sin sesión vigente, cualquier página lleva a /ingresar recordando a dónde se quería ir.
 * Es un filtro rápido: la API rechaza igual cualquier pedido sin un token válido.
 */
export function proxy(request: NextRequest) {
  if (leerToken(request.cookies.get(COOKIE_SESION)?.value)) return NextResponse.next();

  const destino = request.nextUrl.pathname + request.nextUrl.search;
  const url = new URL("/ingresar", request.url);
  if (destino !== "/") url.searchParams.set("desde", destino);
  return NextResponse.redirect(url);
}

export const config = {
  // Todo menos la pantalla de ingreso, los archivos de Next.js y el ícono.
  matcher: ["/((?!ingresar|_next/static|_next/image|favicon.ico).*)"],
};
