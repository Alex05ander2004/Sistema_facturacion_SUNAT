"use client";

import { Aviso } from "@/components/ui";

export default function ErrorDePagina({ error, reset }: { error: Error & { digest?: string }; reset: () => void }) {
  return (
    <div className="max-w-xl space-y-4">
      <h1 className="text-xl font-semibold text-slate-900">No se pudo cargar esta página</h1>
      <Aviso>
        {/* En producción Next.js oculta el mensaje de los errores del servidor; queda el digest para los logs. */}
        {error.digest ? "Revisa que la API de facturación esté corriendo." : error.message}
      </Aviso>
      <button className="boton-secundario" onClick={reset}>
        Reintentar
      </button>
    </div>
  );
}
