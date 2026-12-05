"use client";

import { useId, useState, useTransition } from "react";
import { darDeBaja } from "@/app/acciones";
import { Aviso } from "@/components/ui";

/** Límite de SUNAT para el motivo de la baja (VoidReasonDescription). */
const LARGO_MOTIVO = 100;

/** Los motivos más comunes, para no escribirlos cada vez. Se pueden editar después de elegirlos. */
const SUGERENCIAS = [
  "Error en los datos del cliente",
  "Error en los montos o el IGV",
  "La operación no se realizó",
  "Comprobante emitido por duplicado",
];

export function FormularioBaja({ comprobanteId, numero }: { comprobanteId: number; numero: string }) {
  const idBase = useId();
  const [motivo, setMotivo] = useState("");
  const [entendido, setEntendido] = useState(false);
  const [error, setError] = useState<string>();
  const [enviando, iniciar] = useTransition();

  const enviar = (e: React.FormEvent) => {
    e.preventDefault();
    if (!motivo.trim()) return setError("Escribe el motivo: va en la comunicación que recibe SUNAT.");
    if (!entendido) return setError("Confirma que entiendes que la baja no se puede deshacer.");
    setError(undefined);
    iniciar(async () => setError((await darDeBaja(comprobanteId, motivo.trim()))?.error));
  };

  return (
    <form onSubmit={enviar} className="tarjeta space-y-5 p-5 xl:self-start">
      <div>
        <div className="flex items-baseline justify-between">
          <label htmlFor={`${idBase}-motivo`} className="etiqueta">
            Motivo
          </label>
          <span className={`monto text-[13px] ${motivo.length >= LARGO_MOTIVO ? "text-rechazado" : "text-texto-suave"}`}>
            {motivo.length}/{LARGO_MOTIVO}
          </span>
        </div>
        <textarea
          id={`${idBase}-motivo`}
          className="campo min-h-20"
          maxLength={LARGO_MOTIVO}
          placeholder="Por ejemplo: se facturó al cliente equivocado."
          value={motivo}
          onChange={(e) => setMotivo(e.target.value)}
        />
        <div className="mt-2 flex flex-wrap gap-1.5" role="group" aria-label="Motivos frecuentes">
          {SUGERENCIAS.map((s) => (
            <button
              key={s}
              type="button"
              onClick={() => setMotivo(s)}
              aria-pressed={motivo === s}
              className={`cursor-pointer rounded-[3px] border px-2.5 py-1 text-[14px] transition-colors focus-visible:outline-2 focus-visible:outline-sello ${
                motivo === s
                  ? "border-tinta bg-tinta/8 font-semibold text-tinta"
                  : "border-renglon bg-hoja text-texto-suave hover:border-tinta/50 hover:text-texto"
              }`}
            >
              {s}
            </button>
          ))}
        </div>
      </div>

      <label className="flex items-start gap-2.5 border-t border-renglon-suave pt-4 text-[15px] text-texto">
        <input
          type="checkbox"
          className="mt-1 accent-numeradora"
          checked={entendido}
          onChange={(e) => setEntendido(e.target.checked)}
        />
        <span>
          Entiendo que la baja no se puede deshacer y que el número <span className="numero font-bold">{numero}</span>{" "}
          no se vuelve a usar.
        </span>
      </label>

      {error && <Aviso>{error}</Aviso>}

      <button
        type="submit"
        disabled={enviando}
        className="boton w-full bg-numeradora py-2.5 hover:bg-numeradora/85 sm:w-auto sm:px-6"
      >
        {enviando ? "Enviando a SUNAT…" : "Comunicar la baja a SUNAT"}
      </button>
    </form>
  );
}
