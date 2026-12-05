"use client";

import { useActionState, useState } from "react";
import { ingresar } from "@/app/acciones";
import { Aviso } from "@/components/ui";

export function FormularioIngreso({ desde, vencida }: { desde: string; vencida: boolean }) {
  const [estado, accion, ingresando] = useActionState(ingresar, undefined);
  const [verClave, setVerClave] = useState(false);

  return (
    <form action={accion} className="space-y-5">
      <input type="hidden" name="desde" value={desde} />
      {estado?.error ? (
        <Aviso>{estado.error}</Aviso>
      ) : (
        vencida && <Aviso tipo="info">Tu sesión terminó. Vuelve a ingresar para continuar.</Aviso>
      )}
      <div>
        <label htmlFor="correo" className="etiqueta">
          Correo
        </label>
        <input
          id="correo"
          name="correo"
          type="email"
          className="campo"
          autoComplete="username"
          required
          autoFocus
          defaultValue={estado?.valores?.correo}
        />
      </div>
      <div>
        <div className="mb-1 flex items-baseline justify-between">
          <label htmlFor="clave" className="etiqueta mb-0">
            Contraseña
          </label>
          <button
            type="button"
            className="enlace text-sm"
            aria-controls="clave"
            aria-pressed={verClave}
            onClick={() => setVerClave((v) => !v)}
          >
            {verClave ? "Ocultar" : "Mostrar"}
          </button>
        </div>
        <input
          id="clave"
          name="clave"
          type={verClave ? "text" : "password"}
          className="campo"
          autoComplete="current-password"
          required
        />
        <p className="ayuda">Tras 5 intentos fallidos la cuenta se bloquea 15 minutos.</p>
      </div>
      <button className="boton w-full" disabled={ingresando}>
        {ingresando ? "Ingresando…" : "Ingresar"}
      </button>
    </form>
  );
}
