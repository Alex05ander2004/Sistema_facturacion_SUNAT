import { API_URL, autorizacion } from "@/lib/api";

const TIPOS = { xml: "xml", cdr: "cdr" } as const;

/** Pasa el XML firmado o el CDR de un resumen diario desde la API al navegador. */
export async function GET(_: Request, { params }: RouteContext<"/resumenes/[id]/[tipo]">) {
  const { id, tipo } = await params;
  if (!(tipo in TIPOS) || !/^\d+$/.test(id)) return new Response("No encontrado", { status: 404 });

  const respuesta = await fetch(`${API_URL}/api/resumenes/${id}/${TIPOS[tipo as keyof typeof TIPOS]}`, {
    headers: await autorizacion(),
  }).catch(() => null);
  if (!respuesta) return new Response("La API de facturación no está disponible.", { status: 503 });
  if (!respuesta.ok) return new Response("No encontrado", { status: respuesta.status });

  const cabeceras = new Headers({ "Content-Type": respuesta.headers.get("Content-Type") ?? "application/octet-stream" });
  const disposicion = respuesta.headers.get("Content-Disposition");
  if (disposicion) cabeceras.set("Content-Disposition", disposicion);
  return new Response(respuesta.body, { headers: cabeceras });
}
