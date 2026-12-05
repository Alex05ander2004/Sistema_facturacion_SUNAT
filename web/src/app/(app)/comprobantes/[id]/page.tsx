import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Cargando, EstadoSunat } from "@/components/ui";
import { api, ErrorApi } from "@/lib/api";
import { ESTADOS, formatoFecha, formatoFechaHora, formatoSoles, TIPOS_DOCUMENTO, UNIDADES } from "@/lib/formato";
import { BotonConsultar } from "./boton-consultar";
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
      <Link href="/" className="enlace text-sm">
        Volver a comprobantes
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
      {/* El número va en rojo de numeradora, como en un talonario impreso. */}
      <header className="mt-3 mb-7 flex flex-wrap items-end gap-x-5 gap-y-2">
        <h1 className="leading-none">
          <span className="block text-lg font-semibold text-texto-suave">
            {c.tipo === "Factura" ? "Factura electrónica" : "Boleta de venta electrónica"}
          </span>
          <span className="numero text-[40px] font-bold text-numeradora">{c.numero}</span>
        </h1>
        <div className="flex items-center gap-3 pb-1.5">
          <EstadoSunat estado={c.estado} />
          <span className="text-texto-suave">Emitida el {formatoFecha(c.fechaEmision)}</span>
        </div>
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

          <section className="tarjeta overflow-x-auto">
            <table className="libro">
              <thead>
                <tr>
                  <th>Descripción</th>
                  <th className="text-right">Cantidad</th>
                  <th className="text-right">P. unit. (con IGV)</th>
                  <th className="text-right">Valor venta</th>
                  <th className="text-right">IGV</th>
                </tr>
              </thead>
              <tbody>
                {c.lineas.map((l) => (
                  <tr key={l.orden}>
                    <td className="min-w-44">
                      {l.descripcion}
                      <span className="block text-[13px] text-texto-suave">{l.codigo}</span>
                    </td>
                    <td className="monto text-right whitespace-nowrap">
                      {l.cantidad} <span className="text-[13px] text-texto-suave">{UNIDADES[l.unidadMedida] ?? l.unidadMedida}</span>
                    </td>
                    <td className="monto text-right whitespace-nowrap">{formatoSoles(l.precioUnitario)}</td>
                    <td className="monto text-right whitespace-nowrap">{formatoSoles(l.valorVenta)}</td>
                    <td className="monto text-right whitespace-nowrap">{formatoSoles(l.igv)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            <dl className="monto ml-auto w-72 space-y-1.5 border-t-[3px] border-double border-renglon px-4 py-3">
              <Total etiqueta="Op. gravada" valor={c.totalGravado} />
              <Total etiqueta="IGV (18%)" valor={c.totalIgv} />
              <Total etiqueta="Importe total" valor={c.total} fuerte />
            </dl>
          </section>

          <section className="tarjeta overflow-x-auto">
            <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">
              Representación impresa
            </h2>
            <iframe src={archivo("pdf")} title={`PDF de ${c.numero}`} className="h-[720px] w-full bg-papel" />
          </section>
        </div>

        <aside className="space-y-6">
          <section className="tarjeta space-y-4 p-5">
            <h2 className="font-bold text-texto">Respuesta de SUNAT</h2>
            <p className="text-sm text-texto-suave">{ESTADOS[c.estado].ayuda}</p>
            {c.sunat.descripcion && (
              <div className="rounded-[3px] border border-renglon-suave bg-papel/60 p-3 text-[15px]">
                {c.sunat.codigo && <span className="monto mr-1 font-semibold">[{c.sunat.codigo}]</span>}
                {c.sunat.descripcion}
              </div>
            )}
            {c.sunat.observaciones.length > 0 && (
              <div>
                <p className="etiqueta">Observaciones</p>
                <ul className="list-disc space-y-1 pl-5 text-sm text-pendiente">
                  {c.sunat.observaciones.map((o) => (
                    <li key={o}>{o}</li>
                  ))}
                </ul>
              </div>
            )}
            <dl className="space-y-1 text-sm text-texto-suave">
              <div>Intentos de envío: {c.sunat.intentos}</div>
              {c.sunat.fechaRespuesta && <div>Último intento: {formatoFechaHora(c.sunat.fechaRespuesta)}</div>}
              {c.sunat.proximoIntento && <div>Próximo reintento: {formatoFechaHora(c.sunat.proximoIntento)}</div>}
            </dl>
            {c.estado === "Pendiente" && <BotonEnviar id={c.id} />}
            {c.tipo === "Factura" && (c.estado === "Error" || (c.estado === "Pendiente" && c.sunat.intentos > 0)) && (
              <BotonConsultar id={c.id} />
            )}
          </section>

          <section className="tarjeta space-y-3 p-5">
            <h2 className="font-bold text-texto">Archivos</h2>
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
              <p className="text-[13px] break-all text-texto-suave">
                <span className="font-semibold text-texto-suave">Valor resumen:</span> {c.hashFirma}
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
      <p className="font-semibold text-texto">{valor}</p>
    </div>
  );
}

function Total({ etiqueta, valor, fuerte = false }: { etiqueta: string; valor: number; fuerte?: boolean }) {
  return (
    <div className={`flex justify-between ${fuerte ? "pt-1.5 text-[17px] font-bold text-texto" : "text-texto-suave"}`}>
      <dt>{etiqueta}</dt>
      <dd className={fuerte ? "total-final" : undefined}>{formatoSoles(valor)}</dd>
    </div>
  );
}
