"use client";

import { useState, useTransition } from "react";
import { consultarCdr, type Resultado } from "@/app/acciones";

/** Pregunta a SUNAT si ya tiene el CDR de una factura cuyo resultado no se conoce. */
export function BotonConsultar({ id }: { id: number }) {
  const [resultado, setResultado] = useState<Resultado>();
  const [consultando, iniciar] = useTransition();

  return (
    <div className="space-y-2 border-t border-renglon-suave pt-4">
      <p className="text-sm text-texto-suave">
        Si SUNAT llegó a recibir esta factura, la consulta trae su constancia (CDR) y corrige el estado.
      </p>
      <button
        className="boton-secundario w-full"
        disabled={consultando}
        onClick={() => iniciar(async () => setResultado(await consultarCdr(id)))}
      >
        {consultando ? "Consultando a SUNAT…" : "Consultar CDR en SUNAT"}
      </button>
      {resultado?.error && <p className="text-sm text-rechazado">{resultado.error}</p>}
      {resultado?.ok && <p className="text-sm text-aceptado">{resultado.ok}</p>}
    </div>
  );
}
