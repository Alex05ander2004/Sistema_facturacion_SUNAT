import Link from "next/link";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api, type PanelVentas, type PeriodoVentas } from "@/lib/api";
import {
  formatoFecha,
  formatoMonto,
  type Moneda,
  plazoCuota,
} from "@/lib/formato";
import { GraficoVentas } from "./grafico-ventas";

export default function Inicio() {
  return (
    <>
      <Encabezado
        titulo="Inicio"
        descripcion="Lo vendido hoy y en el mes. Las notas de crédito restan; los rechazados y los dados de baja no cuentan."
      >
        <Link href="/emitir" className="boton">
          Emitir comprobante
        </Link>
      </Encabezado>
      <Suspense fallback={<Cargando filas={6} />}>
        <Contenido />
      </Suspense>
    </>
  );
}

/** "2026-12-06" → "diciembre de 2026", sin que la zona horaria corra el día. */
const nombreMes = (iso: string) =>
  new Intl.DateTimeFormat("es-PE", {
    month: "long",
    year: "numeric",
    timeZone: "UTC",
  }).format(new Date(`${iso}T12:00:00Z`));

async function Contenido() {
  const panel = await api.panel();
  const mes = nombreMes(panel.hoy);
  const totalDelDia = (d: PanelVentas["ultimosDias"][number], moneda: Moneda) =>
    d.totales.find((t) => t.moneda === moneda)?.total ?? 0;
  const dolaresEnElGrafico = panel.ultimosDias.reduce(
    (suma, d) => suma + totalDelDia(d, "USD"),
    0,
  );

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] items-start gap-6 xl:grid-cols-[minmax(0,1fr)_20rem]">
      <div className="space-y-6">
        <section className="tarjeta overflow-x-auto">
          <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">
            Cuadre
          </h2>
          <table className="libro">
            <thead>
              <tr>
                <th>Periodo</th>
                <th className="text-right max-sm:hidden">Comprobantes</th>
                <th className="text-right">Vendido</th>
                <th className="text-right">IGV</th>
              </tr>
            </thead>
            <tbody>
              <FilaCuadre
                titulo="Hoy"
                detalle={formatoFecha(panel.hoy)}
                periodo={panel.dia}
              />
              <FilaCuadre titulo="Este mes" detalle={mes} periodo={panel.mes} />
            </tbody>
          </table>
        </section>

        <section className="tarjeta p-5">
          <h2 className="font-bold text-texto">
            Ventas de los últimos 30 días, en soles
          </h2>
          <p className="mb-5 text-sm text-texto-suave">
            Por fecha de emisión, ya restadas las notas de crédito.
          </p>
          <GraficoVentas
            dias={panel.ultimosDias.map((d) => ({
              fecha: d.fecha,
              total: totalDelDia(d, "PEN"),
            }))}
            moneda="PEN"
          />
          {dolaresEnElGrafico > 0 && (
            <p className="mt-4 border-t border-renglon-suave pt-3 text-sm text-texto-suave">
              Además,{" "}
              <span className="monto font-semibold text-texto">
                {formatoMonto(dolaresEnElGrafico, "USD")}
              </span>{" "}
              en dólares en el mismo periodo. No se suman a los soles: el
              sistema no aplica tipo de cambio.
            </p>
          )}
          <details className="mt-4 text-sm">
            <summary className="enlace inline cursor-pointer">
              Ver como tabla
            </summary>
            <table className="libro mt-3">
              <thead>
                <tr>
                  <th>Fecha</th>
                  <th className="text-right">Soles</th>
                  <th className="text-right">Dólares</th>
                </tr>
              </thead>
              <tbody>
                {panel.ultimosDias
                  .filter((d) => d.totales.length > 0)
                  .toReversed()
                  .map((d) => (
                    <tr key={d.fecha}>
                      <td className="monto">{formatoFecha(d.fecha)}</td>
                      <td className="monto text-right">
                        {formatoMonto(totalDelDia(d, "PEN"), "PEN")}
                      </td>
                      <td className="monto text-right">
                        {formatoMonto(totalDelDia(d, "USD"), "USD")}
                      </td>
                    </tr>
                  ))}
              </tbody>
            </table>
          </details>
        </section>
      </div>

      <div className="space-y-6">
        <PorAtender atencion={panel.atencion} />
        <PorCobrar porCobrar={panel.porCobrar} hoy={panel.hoy} />
      </div>
    </div>
  );
}

function FilaCuadre({
  titulo,
  detalle,
  periodo,
}: {
  titulo: string;
  detalle: string;
  periodo: PeriodoVentas;
}) {
  // Sin ventas se muestra S/ 0.00, no una celda vacía.
  const monedas =
    periodo.porMoneda.length > 0
      ? periodo.porMoneda
      : [{ moneda: "PEN" as Moneda, total: 0, igv: 0 }];
  return (
    <tr>
      <td>
        <span className="font-semibold text-texto">{titulo}</span>
        <span className="monto block text-[13px] text-texto-suave">
          {detalle}
        </span>
      </td>
      <td className="monto text-right max-sm:hidden">{periodo.comprobantes}</td>
      <td className="monto text-right font-semibold whitespace-nowrap">
        {monedas.map((m) => (
          <span key={m.moneda} className="block">
            {formatoMonto(m.total, m.moneda)}
          </span>
        ))}
        {monedas.some((m) => m.moneda !== "PEN") && (
          <span className="block text-[13px] font-normal text-texto-suave">
            todo en soles {formatoMonto(periodo.enSoles, "PEN")}
            {periodo.sinTipoCambio > 0 &&
              `; faltan ${periodo.sinTipoCambio} sin tipo de cambio`}
          </span>
        )}
      </td>
      <td className="monto text-right whitespace-nowrap text-texto-suave">
        {monedas.map((m) => (
          <span key={m.moneda} className="block">
            {formatoMonto(m.igv, m.moneda)}
          </span>
        ))}
      </td>
    </tr>
  );
}

function PorAtender({ atencion }: { atencion: PanelVentas["atencion"] }) {
  const renglones = [
    {
      cantidad: atencion.rechazados,
      texto: (n: number) =>
        n === 1 ? "rechazado por SUNAT" : "rechazados por SUNAT",
      ayuda: "Corrige el dato y emite uno nuevo.",
      href: "/comprobantes?estado=Rechazado",
      clase: "text-rechazado",
    },
    {
      cantidad: atencion.conError,
      texto: () => "con error de envío",
      ayuda: "SUNAT no respondió tras varios intentos.",
      href: "/comprobantes?estado=Error",
      clase: "text-error",
    },
    {
      cantidad: atencion.pendientes,
      texto: () => "por enviar",
      ayuda: "El envío automático los manda en segundos.",
      href: "/comprobantes?estado=Pendiente",
      clase: "text-pendiente",
    },
    {
      cantidad: atencion.boletasPorInformar,
      texto: (n: number) =>
        n === 1 ? "boleta o nota por informar" : "boletas y notas por informar",
      ayuda: atencion.plazoMasProximo
        ? `En el resumen diario, a más tardar el ${formatoFecha(atencion.plazoMasProximo)}.`
        : "En el resumen diario.",
      href: "/resumenes",
      clase: "text-pendiente",
    },
  ].filter((r) => r.cantidad > 0);

  return (
    <section className="tarjeta">
      <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">
        Por atender
      </h2>
      {renglones.length === 0 ? (
        <p className="px-4 py-5 text-texto-suave">
          Nada pendiente: todo lo emitido ya tiene respuesta de SUNAT.
        </p>
      ) : (
        <ul className="divide-y divide-renglon-suave">
          {renglones.map((r) => (
            <li key={r.href + r.clase}>
              <Link
                href={r.href}
                className="block px-4 py-3 transition-colors hover:bg-papel/60 focus-visible:outline-2 focus-visible:outline-sello"
              >
                <span className={`font-semibold ${r.clase}`}>
                  <span className="monto">{r.cantidad}</span>{" "}
                  {r.texto(r.cantidad)}
                </span>
                <span className="block text-[13px] text-texto-suave">
                  {r.ayuda}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

/** Cuotas de facturas al crédito sin cobrar: cuánto falta, cuánto ya venció y qué vence pronto. */
function PorCobrar({
  porCobrar,
  hoy,
}: {
  porCobrar: PanelVentas["porCobrar"];
  hoy: string;
}) {
  return (
    <section className="tarjeta">
      <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">
        Por cobrar
      </h2>
      {porCobrar.porMoneda.length === 0 ? (
        <p className="px-4 py-5 text-texto-suave">
          Ninguna cuota pendiente. Las facturas al crédito aparecen aquí hasta
          que marques sus cuotas como cobradas.
        </p>
      ) : (
        <>
          <dl className="space-y-3 px-4 py-3">
            {porCobrar.porMoneda.map((m) => (
              <div key={m.moneda}>
                <dt className="sr-only">Pendiente en {m.moneda}</dt>
                <dd>
                  <span className="monto block text-2xl font-bold text-texto">
                    {formatoMonto(m.pendiente, m.moneda)}
                  </span>
                  <span className="block text-[13px] text-texto-suave">
                    en <span className="monto">{m.cuotas}</span>{" "}
                    {m.cuotas === 1 ? "cuota" : "cuotas"}
                    {m.cuotasVencidas > 0 && (
                      <>
                        ;{" "}
                        <span className="font-semibold text-numeradora">
                          <span className="monto">
                            {formatoMonto(m.vencido, m.moneda)}
                          </span>{" "}
                          {m.cuotasVencidas === 1
                            ? "ya venció"
                            : "ya vencieron"}
                        </span>
                      </>
                    )}
                  </span>
                </dd>
              </div>
            ))}
          </dl>
          {porCobrar.proximas.length > 0 && (
            <ul className="divide-y divide-renglon-suave border-t border-renglon">
              {porCobrar.proximas.map((q) => {
                const plazo = plazoCuota(q.vencimiento, hoy);
                return (
                  <li key={`${q.comprobanteId}-${q.cuota}`}>
                    <Link
                      href={`/comprobantes/${q.comprobanteId}`}
                      className="grid grid-cols-[minmax(0,1fr)_auto] gap-x-3 px-4 py-3 transition-colors hover:bg-papel/60 focus-visible:outline-2 focus-visible:outline-sello"
                    >
                      <span className="truncate font-semibold text-texto">
                        {q.cliente}
                      </span>
                      <span className="monto text-right font-semibold whitespace-nowrap text-texto">
                        {formatoMonto(q.monto, q.moneda)}
                      </span>
                      <span className="text-[13px] text-texto-suave">
                        <span className="numero text-numeradora">
                          {q.numero}
                        </span>
                        {q.totalCuotas > 1 &&
                          `, cuota ${q.cuota} de ${q.totalCuotas}`}
                      </span>
                      <span
                        className={`text-right text-[13px] whitespace-nowrap ${
                          plazo.vencida
                            ? "font-semibold text-numeradora"
                            : "text-texto-suave"
                        }`}
                      >
                        {plazo.texto}
                      </span>
                    </Link>
                  </li>
                );
              })}
            </ul>
          )}
        </>
      )}
    </section>
  );
}
