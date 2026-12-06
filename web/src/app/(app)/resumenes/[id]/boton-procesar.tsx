"use client";

import { useState, useTransition } from "react";
import { procesarResumen, type Resultado } from "@/app/acciones";

/** Envía el resumen que quedó pendiente, o pregunta a SUNAT por su ticket. */
export function BotonProcesarResumen({ id, pendiente }: { id: number; pendiente: boolean }) {
  const [resultado, setResultado] = useState<Resultado>();
  const [procesando, iniciar] = useTransition();

  return (
    <div className="space-y-2">
      <button
        className="boton-secundario w-full"
        disabled={procesando}
        onClick={() => iniciar(async () => setResultado(await procesarResumen(id)))}
      >
        {procesando ? "Consultando a SUNAT…" : pendiente ? "Enviar ahora a SUNAT" : "Consultar el ticket en SUNAT"}
      </button>
      {resultado?.error && <p className="text-sm text-rechazado">{resultado.error}</p>}
      {resultado?.ok && <p className="text-sm text-texto-suave">{resultado.ok}</p>}
    </div>
  );
}
