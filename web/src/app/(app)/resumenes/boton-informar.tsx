"use client";

import { useState, useTransition } from "react";
import { informarResumen, type Resultado } from "@/app/acciones";

/** Arma, firma y envía el resumen de esa fecha; al terminar abre el resumen con la respuesta de SUNAT. */
export function BotonInformar({ fecha, esHoy }: { fecha: string; esHoy: boolean }) {
  const [resultado, setResultado] = useState<Resultado>();
  const [enviando, iniciar] = useTransition();

  return (
    <div className="flex flex-col items-end gap-1">
      <button
        className={`${esHoy ? "boton" : "boton-secundario"} whitespace-nowrap`}
        disabled={enviando}
        onClick={() => iniciar(async () => setResultado(await informarResumen(fecha)))}
      >
        {enviando ? "Enviando a SUNAT…" : esHoy ? "Enviar el resumen de hoy" : "Enviar ahora"}
      </button>
      {resultado?.error && <p className="max-w-64 text-left text-sm text-rechazado">{resultado.error}</p>}
    </div>
  );
}
