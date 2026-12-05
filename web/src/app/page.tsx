import Link from "next/link";
import { Suspense } from "react";
import { Cargando, EstadoSunat, Encabezado } from "@/components/ui";
import { api, type EstadoSunat as Estado } from "@/lib/api";
import { ESTADOS, formatoFecha, formatoSoles } from "@/lib/formato";

const TAMANO = 20;
const FILTROS: (Estado | undefined)[] = [undefined, "Pendiente", "Aceptado", "Rechazado", "Error"];

export default function Comprobantes({ searchParams }: PageProps<"/">) {
  return (
    <>
      <Encabezado titulo="Comprobantes" descripcion="Facturas y boletas emitidas, de la más reciente a la más antigua.">
        <Link href="/emitir" className="boton">
          Emitir comprobante
        </Link>
      </Encabezado>
      <Suspense fallback={<Cargando />}>
        <Lista searchParams={searchParams} />
      </Suspense>
    </>
  );
}

async function Lista({ searchParams }: Pick<PageProps<"/">, "searchParams">) {
  const q = await searchParams;
  const estado = FILTROS.find((f) => f && f === q.estado);
  const pagina = Math.max(1, Number(q.pagina) || 1);
  const comprobantes = await api.comprobantes(estado, pagina, TAMANO);

  const enlace = (cambios: { estado?: Estado; pagina?: number }) => {
    const p = new URLSearchParams();
    const e = "estado" in cambios ? cambios.estado : estado;
    if (e) p.set("estado", e);
    if ((cambios.pagina ?? 1) > 1) p.set("pagina", String(cambios.pagina));
    return p.size ? `/?${p}` : "/";
  };

  return (
    <>
      <nav className="mb-4 flex gap-1" aria-label="Filtrar por estado">
        {FILTROS.map((f) => (
          <Link
            key={f ?? "todos"}
            href={enlace({ estado: f })}
            aria-current={f === estado ? "page" : undefined}
            className={`rounded-full px-3 py-1 text-sm transition ${
              f === estado ? "bg-marca-700 text-white" : "text-slate-600 hover:bg-slate-200/70"
            }`}
          >
            {f ? ESTADOS[f].etiqueta : "Todos"}
          </Link>
        ))}
      </nav>

      <div className="tarjeta overflow-hidden">
        {comprobantes.length === 0 ? (
          <div className="px-6 py-14 text-center">
            <p className="font-medium text-slate-700">
              {estado ? `No hay comprobantes en estado ${ESTADOS[estado].etiqueta.toLowerCase()}.` : "Aún no hay comprobantes."}
            </p>
            {!estado && (
              <Link href="/emitir" className="mt-3 inline-block text-sm font-medium text-marca-600 hover:underline">
                Emitir el primero
              </Link>
            )}
          </div>
        ) : (
          <table className="w-full text-sm">
            <thead className="border-b border-slate-200 bg-slate-50 text-left text-xs font-medium text-slate-500">
              <tr>
                <th className="px-4 py-2.5">Número</th>
                <th className="px-4 py-2.5">Tipo</th>
                <th className="px-4 py-2.5">Fecha</th>
                <th className="px-4 py-2.5">Cliente</th>
                <th className="px-4 py-2.5 text-right">Total</th>
                <th className="px-4 py-2.5">SUNAT</th>
                <th className="px-4 py-2.5">
                  <span className="sr-only">Archivos</span>
                </th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {comprobantes.map((c) => (
                <tr key={c.id} className="group hover:bg-slate-50">
                  <td className="px-4 py-2.5">
                    <Link href={`/comprobantes/${c.id}`} className="monto font-medium whitespace-nowrap text-marca-700 hover:underline">
                      {c.numero}
                    </Link>
                  </td>
                  <td className="px-4 py-2.5 text-slate-600">{c.tipo}</td>
                  <td className="monto px-4 py-2.5 text-slate-600">{formatoFecha(c.fechaEmision)}</td>
                  <td className="max-w-64 truncate px-4 py-2.5" title={c.cliente}>
                    {c.cliente}
                  </td>
                  <td className="monto px-4 py-2.5 text-right font-medium whitespace-nowrap">{formatoSoles(c.total)}</td>
                  <td className="px-4 py-2.5">
                    <EstadoSunat estado={c.estado} />
                  </td>
                  <td className="px-4 py-2.5 text-right">
                    <a
                      href={`/comprobantes/${c.id}/archivo/pdf`}
                      target="_blank"
                      className="text-xs font-medium text-marca-600 hover:underline"
                    >
                      PDF
                    </a>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {(pagina > 1 || comprobantes.length === TAMANO) && (
        <div className="mt-4 flex items-center justify-between text-sm text-slate-500">
          <span>Página {pagina}</span>
          <div className="flex gap-2">
            {pagina > 1 && (
              <Link href={enlace({ pagina: pagina - 1 })} className="boton-secundario">
                Anterior
              </Link>
            )}
            {comprobantes.length === TAMANO && (
              <Link href={enlace({ pagina: pagina + 1 })} className="boton-secundario">
                Siguiente
              </Link>
            )}
          </div>
        </div>
      )}
    </>
  );
}
