"use client";

import { useState } from "react";
import { formatoFecha, formatoMonto } from "@/lib/formato";

type Dia = { fecha: string; total: number };

/** Tope del eje: el siguiente 1, 2 o 5 por potencia de diez, para que las marcas sean números redondos. */
function topeRedondo(maximo: number) {
  if (maximo <= 0) return 100;
  const potencia = 10 ** Math.floor(Math.log10(maximo));
  return ([1, 2, 5, 10].find((f) => f * potencia >= maximo) ?? 10) * potencia;
}

const diaMes = (iso: string) => formatoFecha(iso).slice(0, 5);

/**
 * Ventas por día en una sola moneda: una barra por día, de tinta, sobre los renglones del libro.
 * Al pasar el puntero o enfocar un día se ve su importe; debajo, la misma información como tabla.
 */
export function GraficoVentas({
  dias,
  moneda,
}: {
  dias: Dia[];
  moneda: string;
}) {
  const [activo, setActivo] = useState<number | null>(null);
  const tope = topeRedondo(Math.max(...dias.map((d) => d.total)));
  const marcas = [tope, tope / 2, 0];
  const hoy = dias.length - 1;
  const alto = (total: number) => `${(Math.max(total, 0) / tope) * 100}%`;

  return (
    <div>
      <div className="flex gap-3">
        {/* Eje: tres marcas redondas, a la izquierda. */}
        <div
          aria-hidden
          className="flex h-48 w-9 shrink-0 flex-col justify-between text-right text-[12px] text-texto-suave"
        >
          {marcas.map((m) => (
            <span
              key={m}
              className="monto -translate-y-1/2 leading-none last:translate-y-0"
            >
              {numeroCorto(m)}
            </span>
          ))}
        </div>
        <div className="relative h-48 flex-1">
          {marcas.map((m, i) => (
            <div
              key={m}
              aria-hidden
              className={`absolute inset-x-0 border-t ${i === marcas.length - 1 ? "border-renglon" : "border-renglon-suave"}`}
              style={{ top: `${(i / (marcas.length - 1)) * 100}%` }}
            />
          ))}
          <ol
            className="absolute inset-0 flex items-end gap-[2px]"
            aria-label={`Ventas por día en ${moneda === "USD" ? "dólares" : "soles"}`}
          >
            {dias.map((d, i) => (
              <li
                key={d.fecha}
                tabIndex={0}
                aria-label={`${formatoFecha(d.fecha)}: ${formatoMonto(d.total, moneda)}`}
                onMouseEnter={() => setActivo(i)}
                onMouseLeave={() => setActivo(null)}
                onFocus={() => setActivo(i)}
                onBlur={() => setActivo(null)}
                className="group relative flex h-full flex-1 items-end outline-none"
              >
                <span
                  className={`block w-full rounded-t-[4px] transition-colors ${
                    activo === i ? "bg-tinta-oscura" : "bg-tinta"
                  } group-focus-visible:outline-2 group-focus-visible:outline-offset-2 group-focus-visible:outline-sello`}
                  style={{
                    height: d.total > 0 ? `max(${alto(d.total)}, 2px)` : 0,
                  }}
                />
                {i === hoy && d.total > 0 && activo === null && (
                  <span
                    aria-hidden
                    className="monto absolute right-0 mb-1 text-[12px] font-semibold whitespace-nowrap text-texto"
                    style={{ bottom: alto(d.total) }}
                  >
                    {formatoMonto(d.total, moneda)}
                  </span>
                )}
                {activo === i && (
                  <span
                    role="tooltip"
                    className={`absolute bottom-full z-10 mb-2 rounded-[3px] border border-renglon bg-hoja px-2.5 py-1.5 text-[13px] whitespace-nowrap shadow-sm ${
                      i > dias.length / 2 ? "right-0" : "left-0"
                    }`}
                  >
                    <span className="block text-texto-suave">
                      {i === hoy ? "Hoy" : formatoFecha(d.fecha)}
                    </span>
                    <span className="monto block font-semibold text-texto">
                      {formatoMonto(d.total, moneda)}
                    </span>
                  </span>
                )}
              </li>
            ))}
          </ol>
        </div>
      </div>
      <div
        aria-hidden
        className="mt-1.5 flex justify-between pl-12 text-[12px] text-texto-suave"
      >
        <span className="monto">{diaMes(dias[0].fecha)}</span>
        <span className="monto">
          {diaMes(dias[Math.floor(dias.length / 2)].fecha)}
        </span>
        <span>Hoy</span>
      </div>
    </div>
  );
}

const numeroCorto = (n: number) =>
  n >= 1000
    ? `${new Intl.NumberFormat("es-PE", { maximumFractionDigits: 1 }).format(n / 1000)} mil`
    : String(n);
