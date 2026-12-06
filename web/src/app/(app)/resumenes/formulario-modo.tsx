"use client";

import { useActionState, useState } from "react";
import { cambiarEnvioBoletas } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { ModoEnvioBoletas } from "@/lib/api";

const MODOS: Record<ModoEnvioBoletas, { nombre: string; ayuda: string }> = {
  Individual: {
    nombre: "Una por una",
    ayuda: "Cada boleta va a SUNAT al emitirla y su respuesta llega al momento.",
  },
  ResumenDiario: {
    nombre: "En el resumen diario",
    ayuda: "Se juntan por día y van en un solo envío. La respuesta llega cuando se envía el resumen.",
  },
};

/** El administrador elige cómo se informan las boletas que se emitan desde ahora. */
export function FormularioModo({ modo }: { modo: ModoEnvioBoletas }) {
  const [estado, accion, guardando] = useActionState(cambiarEnvioBoletas, undefined);
  const [elegido, setElegido] = useState<ModoEnvioBoletas>(modo);

  return (
    <form action={accion} className="space-y-3">
      <fieldset className="space-y-2">
        <legend className="sr-only">Cómo se envían las boletas</legend>
        {(Object.keys(MODOS) as ModoEnvioBoletas[]).map((m) => (
          <label
            key={m}
            className={`block cursor-pointer rounded-[4px] border px-3 py-2.5 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
              elegido === m
                ? "border-tinta bg-tinta/5 shadow-[inset_3px_0_0_var(--color-sello)]"
                : "border-renglon hover:border-tinta/50"
            }`}
          >
            <input
              type="radio"
              name="modo"
              value={m}
              checked={elegido === m}
              onChange={() => setElegido(m)}
              className="sr-only"
            />
            <span className={`block ${elegido === m ? "font-semibold text-texto" : "text-texto-suave"}`}>
              {MODOS[m].nombre}
              {modo === m && <span className="font-normal text-texto-suave"> (actual)</span>}
            </span>
            <span className="block text-[13px] text-texto-suave">{MODOS[m].ayuda}</span>
          </label>
        ))}
      </fieldset>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="ok">{estado.ok}</Aviso>}
      <button type="submit" className="boton w-full" disabled={guardando || elegido === modo}>
        {guardando ? "Guardando…" : "Guardar"}
      </button>
    </form>
  );
}
