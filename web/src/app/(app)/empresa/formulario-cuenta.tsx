"use client";

import { useActionState, useId } from "react";
import { cambiarCuentaDetracciones } from "@/app/acciones";
import { Aviso } from "@/components/ui";

/** El administrador registra, cambia o quita la cuenta de detracciones del Banco de la Nación. */
export function FormularioCuenta({ cuenta }: { cuenta: string | null }) {
  const [estado, accion, guardando] = useActionState(
    cambiarCuentaDetracciones,
    undefined,
  );
  const id = useId();

  return (
    <form action={accion} className="space-y-3">
      <div>
        <label htmlFor={id} className="etiqueta">
          Número de cuenta
        </label>
        <input
          id={id}
          name="cuenta"
          className="campo monto"
          inputMode="numeric"
          placeholder="00-123-456789"
          defaultValue={cuenta ?? ""}
          aria-describedby={`${id}-ayuda`}
        />
        <p id={`${id}-ayuda`} className="mt-1 text-[13px] text-texto-suave">
          Solo números y guiones. Déjala vacía para quitarla.
        </p>
      </div>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="ok">{estado.ok}</Aviso>}
      <button type="submit" className="boton w-full" disabled={guardando}>
        {guardando ? "Guardando…" : "Guardar cuenta"}
      </button>
    </form>
  );
}
