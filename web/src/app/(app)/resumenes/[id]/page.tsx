import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Cargando } from "@/components/ui";
import { api, ErrorApi } from "@/lib/api";
import { ESTADOS_BAJA, formatoCredito, formatoFecha, formatoFechaHora, formatoMonto, TIPOS_COMPROBANTE } from "@/lib/formato";
import { BotonProcesarResumen } from "./boton-procesar";

export const metadata = { title: "Resumen diario" };

export default function DetalleResumen({ params }: PageProps<"/resumenes/[id]">) {
  return (
    <>
      <Link href="/resumenes" className="enlace text-sm">
        Volver al resumen diario
      </Link>
      <Suspense fallback={<div className="mt-4"><Cargando filas={6} /></div>}>
        <Detalle params={params} />
      </Suspense>
    </>
  );
}

async function Detalle({ params }: Pick<PageProps<"/resumenes/[id]">, "params">) {
  const { id } = await params;
  if (!/^\d+$/.test(id)) notFound();
  const r = await api.resumen(Number(id)).catch((e) => {
    if (e instanceof ErrorApi && e.status === 404) notFound();
    throw e;
  });
  const estado = ESTADOS_BAJA[r.estado];
  const enCurso = r.estado === "Pendiente" || r.estado === "EnProceso";
  const archivo = (tipo: string) => `/resumenes/${r.id}/${tipo}`;
  // Totales por moneda: un resumen puede informar boletas en soles y en dólares.
  const totales = Object.entries(
    r.lineas.reduce<Record<string, number>>((s, l) => {
      s[l.moneda] = (s[l.moneda] ?? 0) + (l.tipo === "NotaCredito" ? -l.total : l.total);
      return s;
    }, {}),
  );

  return (
    <>
      <header className="mt-3 mb-7 flex flex-wrap items-end gap-x-5 gap-y-2">
        <h1 className="leading-none">
          <span className="block text-lg font-semibold text-texto-suave">Resumen diario de boletas</span>
          <span className="numero text-[40px] font-bold text-numeradora">{r.identificador}</span>
        </h1>
        <p className="pb-1.5 text-texto-suave">
          <span className={`mr-3 font-bold ${estado.clase}`}>{estado.etiqueta}</span>
          Informa lo emitido el {formatoFecha(r.fechaEmision)}
        </p>
      </header>

      <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <section className="tarjeta overflow-x-auto xl:self-start">
          <table className="libro">
            <thead>
              <tr>
                <th className="text-right">Línea</th>
                <th>Comprobante</th>
                <th>Tipo</th>
                <th className="text-right">Importe</th>
              </tr>
            </thead>
            <tbody>
              {r.lineas.map((l) => (
                <tr key={l.orden}>
                  <td className="monto text-right text-texto-suave">{l.orden}</td>
                  <td>
                    <Link
                      href={`/comprobantes/${l.comprobanteId}`}
                      className="numero font-bold text-tinta underline decoration-tinta/25 underline-offset-3 hover:decoration-tinta"
                    >
                      {l.numero}
                    </Link>
                  </td>
                  <td className="text-texto-suave">{TIPOS_COMPROBANTE[l.tipo].corto}</td>
                  <td className={`monto text-right whitespace-nowrap ${l.tipo === "NotaCredito" ? "text-numeradora" : ""}`}>
                    {l.tipo === "NotaCredito" ? formatoCredito(l.total, l.moneda) : formatoMonto(l.total, l.moneda)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <dl className="monto ml-auto w-72 space-y-1 border-t-[3px] border-double border-renglon px-4 py-3">
            {totales.map(([moneda, total]) => (
              <div key={moneda} className="flex justify-between font-bold text-texto">
                <dt>Neto informado</dt>
                <dd className="total-final">{formatoMonto(total, moneda)}</dd>
              </div>
            ))}
          </dl>
        </section>

        <aside className="space-y-6">
          <section className="tarjeta space-y-4 p-5">
            <h2 className="font-bold text-texto">Respuesta de SUNAT</h2>
            {r.descripcion && (
              <div className="rounded-[3px] border border-renglon-suave bg-papel/60 p-3 text-[15px]">
                {r.codigo && <span className="monto mr-1 font-semibold">[{r.codigo}]</span>}
                {r.descripcion}
              </div>
            )}
            {r.observaciones.length > 0 && (
              <ul className="list-disc space-y-1 pl-5 text-sm text-pendiente">
                {r.observaciones.map((o) => (
                  <li key={o}>{o}</li>
                ))}
              </ul>
            )}
            {(r.estado === "Rechazada" || r.estado === "Error") && (
              <p className="text-sm text-texto-suave">
                Los comprobantes de este resumen quedaron sin informar. Corrige la causa y vuelve a enviarlos desde{" "}
                <Link href="/resumenes" className="enlace">
                  el resumen diario
                </Link>
                .
              </p>
            )}
            <dl className="space-y-0.5 text-sm text-texto-suave">
              <div>Generado el {formatoFecha(r.fecha)}</div>
              {r.ticket && <div>Ticket {r.ticket}</div>}
              {r.fechaRespuesta && <div>Última respuesta: {formatoFechaHora(r.fechaRespuesta)}</div>}
              {r.proximoIntento && enCurso && <div>Próxima consulta automática: {formatoFechaHora(r.proximoIntento)}</div>}
            </dl>
            {enCurso && <BotonProcesarResumen id={r.id} pendiente={r.estado === "Pendiente"} />}
          </section>

          <section className="tarjeta space-y-3 p-5">
            <h2 className="font-bold text-texto">Archivos</h2>
            <div className="flex flex-col gap-2">
              <a className="boton-secundario justify-start" href={archivo("xml")} download>
                XML firmado
              </a>
              {r.tieneCdr && (
                <a className="boton-secundario justify-start" href={archivo("cdr")} download>
                  Constancia de SUNAT (ZIP)
                </a>
              )}
            </div>
          </section>
        </aside>
      </div>
    </>
  );
}
