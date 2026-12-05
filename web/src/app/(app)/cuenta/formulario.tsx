"use client";

import { useActionState } from "react";
import { cambiarClave } from "@/app/acciones";
import { Aviso } from "@/components/ui";

export function FormularioClave() {
  const [estado, accion, guardando] = useActionState(cambiarClave, undefined);

  return (
    // React vacía el formulario al terminar la acción: las contraseñas nunca quedan escritas.
    <form action={accion} className="tarjeta space-y-4 p-5">
      <h2 className="font-bold text-texto">Cambiar contraseña</h2>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="ok">{estado.ok}</Aviso>}
      <div>
        <label htmlFor="claveActual" className="etiqueta">
          Contraseña actual
        </label>
        <input id="claveActual" name="claveActual" type="password" className="campo" autoComplete="current-password" required />
      </div>
      <div>
        <label htmlFor="claveNueva" className="etiqueta">
          Nueva contraseña
        </label>
        <input
          id="claveNueva"
          name="claveNueva"
          type="password"
          className="campo"
          autoComplete="new-password"
          minLength={10}
          required
        />
        <p className="ayuda">Al menos 10 caracteres. Una frase corta es fácil de recordar y difícil de adivinar.</p>
      </div>
      <div>
        <label htmlFor="confirmacion" className="etiqueta">
          Repite la nueva contraseña
        </label>
        <input
          id="confirmacion"
          name="confirmacion"
          type="password"
          className="campo"
          autoComplete="new-password"
          minLength={10}
          required
        />
      </div>
      <button className="boton" disabled={guardando}>
        {guardando ? "Guardando…" : "Cambiar contraseña"}
      </button>
      <p className="text-[13px] text-texto-suave">Se cerrarán tus sesiones abiertas en otros equipos.</p>
    </form>
  );
}
