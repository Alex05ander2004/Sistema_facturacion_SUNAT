"use client";

import { useState, useTransition } from "react";
import { anularCobroCuota, cobrarCuota, type Resultado } from "@/app/acciones";

/** Registra o deshace el cobro de una cuota. Solo queda en el sistema: SUNAT no se entera. */
export function BotonCobro({
  id,
  numero,
  cobrada,
}: {
  id: number;
  numero: number;
  cobrada: boolean;
}) {
  const [resultado, setResultado] = useState<Resultado>();
  const [guardando, iniciar] = useTransition();
  const accion = cobrada ? anularCobroCuota : cobrarCuota;

  return (
    <div className="text-right">
      <button
        type="button"
        className={
          cobrada
            ? "enlace text-sm"
            : "boton-secundario min-h-9 py-1 text-sm whitespace-nowrap"
        }
        disabled={guardando}
        onClick={() =>
          iniciar(async () => setResultado(await accion(id, numero)))
        }
      >
        {guardando ? "Guardando…" : cobrada ? "Deshacer" : "Marcar cobrada"}
      </button>
      {resultado?.error && (
        <p className="mt-1 text-[13px] text-rechazado">{resultado.error}</p>
      )}
    </div>
  );
}
