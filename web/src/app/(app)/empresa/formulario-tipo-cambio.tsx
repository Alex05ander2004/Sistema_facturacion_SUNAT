"use client";

import { useActionState, useId } from "react";
import { registrarTipoCambio } from "@/app/acciones";
import { Aviso } from "@/components/ui";

/** El administrador registra o corrige a mano el tipo de cambio de un día, por ejemplo si SUNAT no responde. */
export function FormularioTipoCambio({ hoy }: { hoy: string }) {
  const [estado, accion, guardando] = useActionState(
    registrarTipoCambio,
    undefined,
  );
  const id = useId();
  const valor = (campo: string, defecto = "") =>
    estado?.valores?.[campo] ?? defecto;

  return (
    <form action={accion} className="space-y-3">
      <div>
        <label htmlFor={`${id}-fecha`} className="etiqueta">
          Día
        </label>
        <input
          id={`${id}-fecha`}
          name="fecha"
          type="date"
          max={hoy}
          className="campo monto"
          defaultValue={valor("fecha", hoy)}
        />
      </div>
      <div className="grid grid-cols-2 gap-3">
        <div>
          <label htmlFor={`${id}-compra`} className="etiqueta">
            Compra
          </label>
          <input
            id={`${id}-compra`}
            name="compra"
            inputMode="decimal"
            placeholder="3.470"
            className="campo monto text-right"
            defaultValue={valor("compra")}
          />
        </div>
        <div>
          <label htmlFor={`${id}-venta`} className="etiqueta">
            Venta
          </label>
          <input
            id={`${id}-venta`}
            name="venta"
            inputMode="decimal"
            placeholder="3.478"
            className="campo monto text-right"
            defaultValue={valor("venta")}
          />
        </div>
      </div>
      <p className="text-[13px] text-texto-suave">
        Con tres decimales, como lo publica SUNAT. Lo ya emitido conserva el
        tipo de cambio con que se emitió.
      </p>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="ok">{estado.ok}</Aviso>}
      <button
        type="submit"
        className="boton-secundario w-full"
        disabled={guardando}
      >
        {guardando ? "Guardando…" : "Registrar tipo de cambio"}
      </button>
    </form>
  );
}
