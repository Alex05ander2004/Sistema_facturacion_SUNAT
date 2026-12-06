import Link from "next/link";
import { Suspense } from "react";
import { Cargando, EstadoSunat, Encabezado } from "@/components/ui";
import {
  api,
  type ComprobanteResumen,
  type EstadoSunat as Estado,
} from "@/lib/api";
import {
  ESTADOS,
  formatoCredito,
  formatoFecha,
  formatoMonto,
  TIPOS_COMPROBANTE,
} from "@/lib/formato";

const TAMANO = 20;
const FILTROS: (Estado | undefined)[] = [
  undefined,
  "Pendiente",
  "Aceptado",
  "Rechazado",
  "Error",
  "Anulado",
];

export default function Comprobantes({
  searchParams,
}: PageProps<"/comprobantes">) {
  return (
    <>
      <Encabezado
        titulo="Comprobantes"
        descripcion="Facturas, boletas y notas emitidas, de la más reciente a la más antigua."
      >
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

async function Lista({
  searchParams,
}: Pick<PageProps<"/comprobantes">, "searchParams">) {
  const q = await searchParams;
  const estado = FILTROS.find((f) => f && f === q.estado);
  const pagina = Math.max(1, Number(q.pagina) || 1);
  const comprobantes = await api.comprobantes(estado, pagina, TAMANO);

  const enlace = (cambios: { estado?: Estado; pagina?: number }) => {
    const p = new URLSearchParams();
    const e = "estado" in cambios ? cambios.estado : estado;
    if (e) p.set("estado", e);
    if ((cambios.pagina ?? 1) > 1) p.set("pagina", String(cambios.pagina));
    return p.size ? `/comprobantes?${p}` : "/comprobantes";
  };

  return (
    <>
      <nav
        className="mb-4 flex flex-wrap gap-1.5"
        aria-label="Filtrar por estado"
      >
        {FILTROS.map((f) => (
          <Link
            key={f ?? "todos"}
            href={enlace({ estado: f })}
            aria-current={f === estado ? "page" : undefined}
            className={`rounded-[3px] border px-3 py-1 text-[15px] transition-colors focus-visible:outline-2 focus-visible:outline-sello ${
              f === estado
                ? "border-tinta bg-tinta font-semibold text-hoja"
                : "border-renglon bg-hoja text-texto-suave hover:border-tinta/50 hover:text-texto"
            }`}
          >
            {f ? ESTADOS[f].etiqueta : "Todos"}
          </Link>
        ))}
      </nav>

      <div className="tarjeta overflow-x-auto">
        {comprobantes.length === 0 ? (
          <div className="px-6 py-14 text-center">
            <p className="font-semibold text-texto">
              {estado
                ? `No hay comprobantes en estado ${ESTADOS[estado].etiqueta.toLowerCase()}.`
                : "Aún no hay comprobantes."}
            </p>
            {!estado && (
              <Link href="/emitir" className="enlace mt-3 inline-block">
                Emitir el primero
              </Link>
            )}
          </div>
        ) : (
          <>
            {/* En el teléfono, un renglón por comprobante en lugar de una tabla que obliga a desplazarse de lado. */}
            <ul className="divide-y divide-renglon-suave md:hidden">
              {comprobantes.map((c) => (
                <li
                  key={c.id}
                  className="relative px-4 py-3 has-focus-visible:outline-2 has-focus-visible:outline-sello"
                >
                  <div className="flex items-baseline justify-between gap-3">
                    <Link
                      href={`/comprobantes/${c.id}`}
                      className="numero font-bold text-tinta outline-none after:absolute after:inset-0"
                    >
                      {c.numero}
                    </Link>
                    <Total c={c} />
                  </div>
                  <p className="mt-0.5 truncate text-texto">{c.cliente}</p>
                  <div className="mt-1.5 flex items-center justify-between gap-3 text-[13px] text-texto-suave">
                    <span>
                      {TIPOS_COMPROBANTE[c.tipo].corto}
                      {c.referencia && (
                        <>
                          {" "}
                          de <span className="numero">{c.referencia}</span>
                        </>
                      )}
                      ,{" "}
                      <span className="monto">
                        {formatoFecha(c.fechaEmision)}
                      </span>
                    </span>
                    <EstadoSunat estado={c.estado} />
                  </div>
                </li>
              ))}
            </ul>
            <table className="libro max-md:hidden">
              <thead>
                <tr>
                  <th>Número</th>
                  <th>Tipo</th>
                  <th>Fecha</th>
                  <th>Cliente</th>
                  <th className="text-right">Total</th>
                  <th>SUNAT</th>
                  <th>
                    <span className="sr-only">Archivos</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {comprobantes.map((c) => (
                  <tr key={c.id}>
                    <td>
                      <Link
                        href={`/comprobantes/${c.id}`}
                        className="numero font-bold whitespace-nowrap text-tinta underline decoration-tinta/25 underline-offset-3 hover:decoration-tinta"
                      >
                        {c.numero}
                      </Link>
                    </td>
                    <td className="whitespace-nowrap text-texto-suave">
                      {TIPOS_COMPROBANTE[c.tipo].corto}
                      {c.referencia && (
                        <span className="block text-[13px]">
                          de <span className="numero">{c.referencia}</span>
                        </span>
                      )}
                    </td>
                    <td className="monto text-texto-suave">
                      {formatoFecha(c.fechaEmision)}
                    </td>
                    <td className="max-w-64 truncate" title={c.cliente}>
                      {c.cliente}
                    </td>
                    <td className="text-right whitespace-nowrap">
                      <Total c={c} />
                    </td>
                    <td>
                      <EstadoSunat estado={c.estado} />
                    </td>
                    <td className="text-right">
                      <a
                        href={`/comprobantes/${c.id}/archivo/pdf`}
                        target="_blank"
                        className="enlace text-sm"
                      >
                        PDF
                      </a>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}
      </div>

      {(pagina > 1 || comprobantes.length === TAMANO) && (
        <div className="mt-4 flex items-center justify-between text-sm text-texto-suave">
          <span>Página {pagina}</span>
          <div className="flex gap-2">
            {pagina > 1 && (
              <Link
                href={enlace({ pagina: pagina - 1 })}
                className="boton-secundario"
              >
                Anterior
              </Link>
            )}
            {comprobantes.length === TAMANO && (
              <Link
                href={enlace({ pagina: pagina + 1 })}
                className="boton-secundario"
              >
                Siguiente
              </Link>
            )}
          </div>
        </div>
      )}
    </>
  );
}

/** Total de la fila: tachado si se dio de baja, en rojo y con signo si es crédito. */
function Total({ c }: { c: ComprobanteResumen }) {
  if (c.estado === "Anulado")
    return (
      <span className="monto text-texto-suave line-through">
        <span className="sr-only">Dado de baja, era </span>
        {c.tipo === "NotaCredito"
          ? formatoCredito(c.total, c.moneda)
          : formatoMonto(c.total, c.moneda)}
      </span>
    );
  if (c.tipo === "NotaCredito")
    return (
      <span className="monto font-semibold text-numeradora">
        <span className="sr-only">Crédito de </span>
        {formatoCredito(c.total, c.moneda)}
      </span>
    );
  return (
    <span className="monto font-semibold">
      {formatoMonto(c.total, c.moneda)}
    </span>
  );
}
