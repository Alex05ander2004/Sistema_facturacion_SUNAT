"use client";

import { useState } from "react";
import { formatoMonto, redondear, sumarDias } from "@/lib/formato";

/** Como el backend: una venta al crédito lleva de 1 a 24 cuotas. */
const MAXIMO_CUOTAS = 24;

interface CuotaEditable {
  clave: number;
  vencimiento: string;
  monto: string;
}

/** Reparte un monto en n cuotas iguales al céntimo; la última absorbe la diferencia. */
function repartir(total: number, n: number) {
  const centimos = Math.round(total * 100);
  const base = Math.floor(centimos / n);
  return Array.from({ length: n }, (_, i) =>
    i === n - 1 ? (centimos - base * (n - 1)) / 100 : base / 100,
  );
}

const aNumero = (texto: string) => Number(texto.replace(",", "."));

/**
 * Estado de un cronograma de cuotas que suma `pendiente`. Mientras nadie toque un monto, las cuotas se reparten
 * solas en partes iguales y siguen al pendiente; el primer monto escrito a mano fija los demás tal como se ven.
 */
export function useCuotas(
  pendiente: number,
  hoy: string,
  iniciales?: { monto: number; vencimiento: string }[],
) {
  const [cuotas, setCuotas] = useState<CuotaEditable[]>(() =>
    iniciales && iniciales.length > 0
      ? iniciales.map((q, i) => ({
          clave: i,
          vencimiento: q.vencimiento,
          monto: q.monto.toFixed(2),
        }))
      : [{ clave: 0, vencimiento: sumarDias(hoy, 30), monto: "" }],
  );
  const [automatico, setAutomatico] = useState(!iniciales?.length);

  const montos = automatico
    ? repartir(pendiente, cuotas.length)
    : cuotas.map((q) => aNumero(q.monto));
  const suma = redondear(
    montos.reduce((s, m) => s + (Number.isFinite(m) ? m : 0), 0),
  );

  const editar = (clave: number, cambios: Partial<CuotaEditable>) => {
    const cambiar = (qs: CuotaEditable[]) =>
      qs.map((q) => (q.clave === clave ? { ...q, ...cambios } : q));
    if (cambios.monto === undefined) return setCuotas(cambiar);
    setCuotas(
      cambiar(
        automatico
          ? cuotas.map((q, i) => ({ ...q, monto: montos[i].toFixed(2) }))
          : cuotas,
      ),
    );
    setAutomatico(false);
  };

  const agregar = () => {
    const ultima = cuotas[cuotas.length - 1]?.vencimiento || hoy;
    setCuotas((qs) => [
      ...qs,
      {
        clave: Math.max(...qs.map((q) => q.clave)) + 1,
        vencimiento: sumarDias(ultima, 30),
        monto: "",
      },
    ]);
    setAutomatico(true);
  };

  const quitar = (clave: number) => {
    setCuotas((qs) => qs.filter((q) => q.clave !== clave));
    setAutomatico(true);
  };

  /** Lo que falla, en las palabras del backend; undefined si el cronograma está bien. */
  const problema = (moneda: string): string | undefined => {
    if (cuotas.some((q) => !q.vencimiento))
      return "Cada cuota debe tener fecha de vencimiento.";
    if (cuotas.some((q) => q.vencimiento <= hoy))
      return "Las cuotas deben vencer después de hoy, la fecha de emisión.";
    if (
      cuotas.some((q, i) => i > 0 && q.vencimiento <= cuotas[i - 1].vencimiento)
    )
      return "Cada cuota debe vencer después de la anterior.";
    if (montos.some((m) => !(m > 0)))
      return "Cada cuota debe ser mayor que cero.";
    if (suma !== pendiente)
      return `Las cuotas suman ${formatoMonto(suma, moneda)} y deben sumar ${formatoMonto(pendiente, moneda)}.`;
  };

  return {
    cuotas,
    montos,
    suma,
    automatico,
    pendiente,
    hoy,
    editar,
    agregar,
    quitar,
    repartirIguales: () => setAutomatico(true),
    problema,
    paraEnviar: () =>
      cuotas.map((q, i) => ({ monto: montos[i], vencimiento: q.vencimiento })),
  };
}

export type Cuotas = ReturnType<typeof useCuotas>;

/** Tabla de cuotas: vencimiento y monto por fila, y debajo cuánto suman contra lo que deben sumar. */
export function EditorCuotas({
  cuotas: c,
  moneda,
  queEs,
  alRepartir,
}: {
  cuotas: Cuotas;
  moneda: string;
  /** Qué es lo que deben sumar, tras "de S/ 600.00": ", el total menos la detracción". */
  queEs?: string;
  alRepartir?: () => void;
}) {
  return (
    <>
      <table className="libro border-t border-renglon [&_td]:px-3 [&_th]:px-3">
        <thead>
          <tr>
            <th className="w-16">Cuota</th>
            <th>Vence</th>
            <th className="w-36 text-right">Monto</th>
            <th className="w-10">
              <span className="sr-only">Quitar</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {c.cuotas.map((q, i) => (
            <tr key={q.clave}>
              <td className="numero text-texto-suave">
                {String(i + 1).padStart(3, "0")}
              </td>
              <td>
                <input
                  type="date"
                  aria-label={`Vencimiento de la cuota ${i + 1}`}
                  className="campo monto max-w-44"
                  min={sumarDias(c.hoy, 1)}
                  value={q.vencimiento}
                  onChange={(e) =>
                    c.editar(q.clave, { vencimiento: e.target.value })
                  }
                />
              </td>
              <td>
                <input
                  aria-label={`Monto de la cuota ${i + 1}`}
                  className="campo monto text-right"
                  inputMode="decimal"
                  value={c.automatico ? c.montos[i].toFixed(2) : q.monto}
                  onChange={(e) => c.editar(q.clave, { monto: e.target.value })}
                />
              </td>
              <td className="text-center">
                <button
                  type="button"
                  onClick={() => c.quitar(q.clave)}
                  disabled={c.cuotas.length === 1}
                  aria-label={`Quitar la cuota ${i + 1}`}
                  className="rounded p-1 text-texto-suave hover:bg-papel hover:text-rechazado disabled:invisible"
                >
                  ✕
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="flex flex-wrap items-center justify-between gap-x-5 gap-y-2 border-t border-renglon px-5 py-3 text-sm">
        <div className="flex flex-wrap gap-x-5 gap-y-1">
          {c.cuotas.length < MAXIMO_CUOTAS && (
            <button type="button" className="enlace" onClick={c.agregar}>
              Agregar cuota
            </button>
          )}
          {!c.automatico && (
            <button
              type="button"
              className="enlace"
              onClick={() => {
                c.repartirIguales();
                alRepartir?.();
              }}
            >
              Repartir en partes iguales
            </button>
          )}
        </div>
        <p
          className={
            c.suma === c.pendiente
              ? "text-texto-suave"
              : "font-semibold text-numeradora"
          }
        >
          Suman{" "}
          <span className="monto font-semibold">
            {formatoMonto(c.suma, moneda)}
          </span>{" "}
          de{" "}
          <span className="monto font-semibold">
            {formatoMonto(c.pendiente, moneda)}
          </span>
          {queEs}
        </p>
      </div>
    </>
  );
}
