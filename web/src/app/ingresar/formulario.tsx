"use client";

import { useActionState, useRef, useState } from "react";
import { ingresar } from "@/app/acciones";
import { Aviso } from "@/components/ui";

/** Cuenta que se muestra en la pantalla de ingreso de la demostración en Docker. */
export type CuentaDemo = { correo: string; clave: string };

export function FormularioIngreso({ desde, vencida, demo }: { desde: string; vencida: boolean; demo?: CuentaDemo }) {
  const [estado, accion, ingresando] = useActionState(ingresar, undefined);
  const [verClave, setVerClave] = useState(false);
  const correo = useRef<HTMLInputElement>(null);
  const clave = useRef<HTMLInputElement>(null);

  return (
    <form action={accion} className="space-y-5">
      <input type="hidden" name="desde" value={desde} />
      {estado?.error ? (
        <Aviso>{estado.error}</Aviso>
      ) : (
        vencida && <Aviso tipo="info">Tu sesión terminó. Vuelve a ingresar para continuar.</Aviso>
      )}
      {demo && (
        <div className="rounded-[4px] border border-dashed border-sello/50 bg-sello/5 px-4 py-3 text-sm">
          <p className="font-semibold text-texto">Cuenta de demostración</p>
          <p className="mt-1 text-texto-suave">
            <span className="numero text-texto">{demo.correo}</span>, contraseña{" "}
            <span className="numero text-texto">{demo.clave}</span>
          </p>
          <button
            type="button"
            className="enlace mt-1.5"
            onClick={() => {
              if (correo.current) correo.current.value = demo.correo;
              if (clave.current) clave.current.value = demo.clave;
            }}
          >
            Usar esta cuenta
          </button>
        </div>
      )}
      <div>
        <label htmlFor="correo" className="etiqueta">
          Correo
        </label>
        <input
          ref={correo}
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
          ref={clave}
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
