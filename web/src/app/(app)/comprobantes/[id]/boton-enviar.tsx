"use client";

import { useState, useTransition } from "react";
import { enviarComprobante, type Resultado } from "@/app/acciones";

export function BotonEnviar({ id }: { id: number }) {
  const [resultado, setResultado] = useState<Resultado>();
  const [enviando, iniciar] = useTransition();

  return (
    <div className="space-y-2">
      <button
        className="boton w-full"
        disabled={enviando}
        onClick={() => iniciar(async () => setResultado(await enviarComprobante(id)))}
      >
        {enviando ? "Enviando a SUNAT…" : "Enviar a SUNAT ahora"}
      </button>
      {resultado?.error && <p className="text-sm text-rechazado">{resultado.error}</p>}
    </div>
  );
}
