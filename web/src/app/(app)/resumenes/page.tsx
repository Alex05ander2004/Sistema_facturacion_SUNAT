import type { Metadata } from "next";
import Link from "next/link";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api, type FechaPorInformar, type ResumenFila } from "@/lib/api";
import { ESTADOS_BAJA, formatoFecha, formatoMonto, hoyEnLima } from "@/lib/formato";
import { usuarioActual } from "@/lib/sesion";
import { BotonInformar } from "./boton-informar";
import { FormularioModo } from "./formulario-modo";

export const metadata: Metadata = { title: "Resumen diario" };

export default function ResumenDiario() {
  return (
    <>
      <Encabezado
        titulo="Resumen diario"
        descripcion="Las boletas y sus notas pueden informarse a SUNAT juntas, una vez por día de emisión, en lugar de una por una."
      />
      <Suspense fallback={<Cargando filas={6} />}>
        <Contenido />
      </Suspense>
    </>
  );
}

async function Contenido() {
  const [emisor, porInformar, enviados, yo] = await Promise.all([
    api.emisor(),
    api.porInformar(),
    api.resumenes(1, 30),
    usuarioActual(),
  ]);
  const porResumen = emisor.envioBoletas === "ResumenDiario";

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] items-start gap-6 xl:grid-cols-[minmax(0,1fr)_22rem]">
      <div className="space-y-6">
        <PorInformar fechas={porInformar} porResumen={porResumen} />
        <Enviados resumenes={enviados} />
      </div>
      <aside className="tarjeta space-y-4 p-5 text-[15px]">
        <h2 className="font-bold text-texto">Cómo se envían las boletas</h2>
        {yo?.rol === "Administrador" ? (
          <FormularioModo modo={emisor.envioBoletas} />
        ) : (
          <p className="text-texto-suave">
            {porResumen
              ? "En el resumen diario. Solo un administrador puede cambiarlo."
              : "Una por una, como las facturas. Solo un administrador puede cambiarlo."}
          </p>
        )}
        <div className="space-y-2 border-t border-renglon-suave pt-4 text-texto-suave">
          <p>
            Cada resumen informa lo emitido en un mismo día. Desde el día siguiente, el envío automático lo manda solo;
            con el botón se envía antes, por ejemplo al cerrar caja.
          </p>
          <p>
            Las facturas siempre se envían una por una. Cambiar el ajuste no mueve lo ya emitido: cada boleta sigue el
            modo que había al emitirla.
          </p>
        </div>
      </aside>
    </div>
  );
}

/** Lo que falta informar, un renglón por fecha de emisión, con su plazo. */
function PorInformar({ fechas, porResumen }: { fechas: FechaPorInformar[]; porResumen: boolean }) {
  const hoy = hoyEnLima();
  return (
    <section className="tarjeta overflow-x-auto">
      <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">Por informar</h2>
      {fechas.length === 0 ? (
        <p className="px-4 py-5 text-texto-suave">
          {porResumen
            ? "Todo lo emitido ya está informado. Las boletas que emitas hoy aparecerán aquí."
            : "Nada pendiente. Mientras las boletas se envíen una por una, no pasan por aquí."}
        </p>
      ) : (
        <table className="libro">
          <thead>
            <tr>
              <th>Emitidas el</th>
              <th className="text-right">Comprobantes</th>
              <th className="text-right">Importe</th>
              <th>Plazo</th>
              <th>
                <span className="sr-only">Acción</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {fechas.map((f) => {
              const esHoy = f.fechaEmision === hoy;
              const vencido = hoy > f.fechaLimite;
              const diasRestantes = Math.round((Date.parse(f.fechaLimite) - Date.parse(hoy)) / 86_400_000);
              return (
                <tr key={f.fechaEmision}>
                  <td className="whitespace-nowrap">
                    <span className="monto font-semibold text-texto">{formatoFecha(f.fechaEmision)}</span>
                    {esHoy && <span className="block text-[13px] text-texto-suave">Hoy, aún puede crecer</span>}
                  </td>
                  <td className="monto text-right">
                    {f.pendientes + f.enError}
                    {f.enError > 0 && (
                      <span className="block text-[13px] text-error">
                        {f.enError === 1 ? "1 por reintentar" : `${f.enError} por reintentar`}
                      </span>
                    )}
                  </td>
                  <td className="monto text-right whitespace-nowrap">
                    {f.totales.map((t) => (
                      <span key={t.moneda} className="block">
                        {formatoMonto(t.total, t.moneda)}
                      </span>
                    ))}
                  </td>
                  <td
                    className={`text-sm whitespace-nowrap ${vencido ? "font-semibold text-rechazado" : diasRestantes <= 2 ? "font-semibold text-pendiente" : "text-texto-suave"}`}
                  >
                    {vencido ? `Venció el ${formatoFecha(f.fechaLimite)}` : `Hasta el ${formatoFecha(f.fechaLimite)}`}
                  </td>
                  <td className="text-right">
                    <BotonInformar fecha={f.fechaEmision} esHoy={esHoy} />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}

function Enviados({ resumenes }: { resumenes: ResumenFila[] }) {
  return (
    <section className="tarjeta overflow-x-auto">
      <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">Enviados</h2>
      {resumenes.length === 0 ? (
        <p className="px-4 py-5 text-texto-suave">Todavía no se envió ningún resumen diario de boletas.</p>
      ) : (
        <table className="libro">
          <thead>
            <tr>
              <th>Resumen</th>
              <th>Boletas del</th>
              <th className="text-right">Comprobantes</th>
              <th>Respuesta de SUNAT</th>
            </tr>
          </thead>
          <tbody>
            {resumenes.map((r) => {
              const estado = ESTADOS_BAJA[r.estado];
              return (
                <tr key={r.id}>
                  <td className="whitespace-nowrap">
                    <Link
                      href={`/resumenes/${r.id}`}
                      className="numero font-bold text-numeradora underline decoration-numeradora/25 underline-offset-3 hover:decoration-numeradora"
                    >
                      {r.identificador}
                    </Link>
                  </td>
                  <td className="monto whitespace-nowrap text-texto-suave">{formatoFecha(r.fechaEmision)}</td>
                  <td className="monto text-right">{r.comprobantes}</td>
                  <td className="min-w-56">
                    <span className={`font-bold ${estado.clase}`}>{estado.etiqueta}</span>
                    {r.descripcion && r.estado !== "Aceptada" && (
                      <span className="block text-[13px] text-texto-suave">
                        {r.codigo && `[${r.codigo}] `}
                        {r.descripcion}
                      </span>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}
