import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Cargando, EstadoSunat } from "@/components/ui";
import { api, ErrorApi } from "@/lib/api";
import { ESTADOS, formatoFecha, formatoFechaHora, formatoSoles, TIPOS_DOCUMENTO, UNIDADES } from "@/lib/formato";
import { BotonEnviar } from "./boton-enviar";

export const metadata = { title: "Comprobante" };

async function cargar(id: string) {
  if (!/^\d+$/.test(id)) notFound();
  try {
    return await api.comprobante(Number(id));
  } catch (e) {
    if (e instanceof ErrorApi && e.status === 404) notFound();
    throw e;
  }
}

export default function DetalleComprobante({ params }: PageProps<"/comprobantes/[id]">) {
  return (
    <>
      <Link href="/" className="text-sm text-slate-500 hover:text-slate-700">
        ← Comprobantes
      </Link>
      <Suspense fallback={<div className="mt-4"><Cargando filas={8} /></div>}>
        <Detalle params={params} />
      </Suspense>
    </>
  );
}

async function Detalle({ params }: Pick<PageProps<"/comprobantes/[id]">, "params">) {
  const c = await cargar((await params).id);
  const archivo = (tipo: string) => `/comprobantes/${c.id}/archivo/${tipo}`;

  return (
    <>

      <header className="mt-2 mb-6 flex flex-wrap items-center gap-3">
        <h1 className="monto text-2xl font-semibold tracking-tight text-slate-900">
          {c.tipo} {c.numero}
        </h1>
        <EstadoSunat estado={c.estado} />
        <span className="text-sm text-slate-500">Emitida el {formatoFecha(c.fechaEmision)}</span>
      </header>

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <div className="space-y-6">
          <section className="tarjeta grid gap-4 p-5 sm:grid-cols-3">
            <Dato etiqueta="Cliente" valor={c.clienteRazonSocial} className="sm:col-span-2" />
            <Dato
              etiqueta="Documento"
              valor={
                c.clienteTipoDocumento === "SinDocumento"
                  ? "Sin documento"
                  : `${TIPOS_DOCUMENTO[c.clienteTipoDocumento]} ${c.clienteNumeroDocumento}`
              }
            />
          </section>

          <section className="tarjeta overflow-hidden">
            <table className="w-full text-sm">
              <thead className="border-b border-slate-200 bg-slate-50 text-left text-xs font-medium text-slate-500">
                <tr>
                  <th className="px-4 py-2.5">Descripción</th>
                  <th className="px-4 py-2.5 text-right">Cantidad</th>
                  <th className="px-4 py-2.5 text-right">P. unit. (con IGV)</th>
                  <th className="px-4 py-2.5 text-right">Valor venta</th>
                  <th className="px-4 py-2.5 text-right">IGV</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {c.lineas.map((l) => (
                  <tr key={l.orden}>
                    <td className="px-4 py-2.5">
                      {l.descripcion}
                      <span className="ml-2 text-xs text-slate-400">{l.codigo}</span>
                    </td>
                    <td className="monto px-4 py-2.5 text-right whitespace-nowrap">
                      {l.cantidad} <span className="text-xs text-slate-400">{UNIDADES[l.unidadMedida] ?? l.unidadMedida}</span>
                    </td>
                    <td className="monto px-4 py-2.5 text-right whitespace-nowrap">{formatoSoles(l.precioUnitario)}</td>
                    <td className="monto px-4 py-2.5 text-right whitespace-nowrap">{formatoSoles(l.valorVenta)}</td>
                    <td className="monto px-4 py-2.5 text-right whitespace-nowrap">{formatoSoles(l.igv)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            <dl className="monto ml-auto w-72 space-y-1.5 border-t border-slate-200 px-4 py-3 text-sm">
              <Total etiqueta="Op. gravada" valor={c.totalGravado} />
              <Total etiqueta="IGV (18%)" valor={c.totalIgv} />
              <Total etiqueta="Importe total" valor={c.total} fuerte />
            </dl>
          </section>

          <section className="tarjeta overflow-hidden">
            <h2 className="border-b border-slate-200 px-4 py-2.5 text-sm font-medium text-slate-700">
              Representación impresa
            </h2>
            <iframe src={archivo("pdf")} title={`PDF de ${c.numero}`} className="h-[720px] w-full bg-slate-100" />
          </section>
        </div>

        <aside className="space-y-6">
          <section className="tarjeta space-y-4 p-5">
            <h2 className="text-sm font-medium text-slate-700">Respuesta de SUNAT</h2>
            <p className="text-sm text-slate-600">{ESTADOS[c.estado].ayuda}</p>
            {c.sunat.descripcion && (
              <div className="rounded-md bg-slate-50 p-3 text-sm">
                {c.sunat.codigo && <span className="monto mr-1 font-medium">[{c.sunat.codigo}]</span>}
                {c.sunat.descripcion}
              </div>
            )}
            {c.sunat.observaciones.length > 0 && (
              <div>
                <p className="etiqueta">Observaciones</p>
                <ul className="list-disc space-y-1 pl-5 text-sm text-amber-800">
                  {c.sunat.observaciones.map((o) => (
                    <li key={o}>{o}</li>
                  ))}
                </ul>
              </div>
            )}
            <dl className="space-y-1 text-xs text-slate-500">
              <div>Intentos de envío: {c.sunat.intentos}</div>
              {c.sunat.fechaRespuesta && <div>Último intento: {formatoFechaHora(c.sunat.fechaRespuesta)}</div>}
              {c.sunat.proximoIntento && <div>Próximo reintento: {formatoFechaHora(c.sunat.proximoIntento)}</div>}
            </dl>
            {c.estado === "Pendiente" && <BotonEnviar id={c.id} />}
          </section>

          <section className="tarjeta space-y-3 p-5">
            <h2 className="text-sm font-medium text-slate-700">Archivos</h2>
            <div className="flex flex-col gap-2">
              <a className="boton-secundario justify-start" href={archivo("pdf")} target="_blank">
                PDF (representación impresa)
              </a>
              <a className="boton-secundario justify-start" href={archivo("xml")} download>
                XML firmado
              </a>
              {c.sunat.tieneCdr && (
                <a className="boton-secundario justify-start" href={archivo("cdr")} download>
                  CDR de SUNAT (ZIP)
                </a>
              )}
            </div>
            {c.hashFirma && (
              <p className="text-xs break-all text-slate-500">
                <span className="font-medium text-slate-600">Valor resumen:</span> {c.hashFirma}
              </p>
            )}
          </section>
        </aside>
      </div>
    </>
  );
}

function Dato({ etiqueta, valor, className = "" }: { etiqueta: string; valor: string; className?: string }) {
  return (
    <div className={className}>
      <p className="etiqueta">{etiqueta}</p>
      <p className="text-sm font-medium text-slate-900">{valor}</p>
    </div>
  );
}

function Total({ etiqueta, valor, fuerte = false }: { etiqueta: string; valor: number; fuerte?: boolean }) {
  return (
    <div className={`flex justify-between ${fuerte ? "pt-1.5 text-base font-semibold text-slate-900" : "text-slate-600"}`}>
      <dt>{etiqueta}</dt>
      <dd>{formatoSoles(valor)}</dd>
    </div>
  );
}
