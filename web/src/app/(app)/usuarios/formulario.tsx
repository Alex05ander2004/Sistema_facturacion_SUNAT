"use client";

import { useActionState } from "react";
import { crearUsuario } from "@/app/acciones";
import { Aviso } from "@/components/ui";

export function FormularioUsuario() {
  const [estado, accion, guardando] = useActionState(crearUsuario, undefined);
  const v = estado?.valores ?? {};

  return (
    <form action={accion} className="tarjeta space-y-4 p-5">
      <h2 className="font-bold text-texto">Nuevo usuario</h2>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="ok">{estado.ok}</Aviso>}
      <div>
        <label htmlFor="nombre" className="etiqueta">
          Nombre
        </label>
        <input id="nombre" name="nombre" className="campo" required maxLength={120} defaultValue={v.nombre} />
      </div>
      <div>
        <label htmlFor="correo" className="etiqueta">
          Correo
        </label>
        <input id="correo" name="correo" type="email" className="campo" required autoComplete="off" defaultValue={v.correo} />
      </div>
      <div>
        <label htmlFor="rol" className="etiqueta">
          Rol
        </label>
        <select id="rol" name="rol" className="campo" defaultValue={v.rol ?? "Operador"}>
          <option value="Operador">Operador: emite comprobantes</option>
          <option value="Administrador">Administrador: además gestiona usuarios</option>
          <option value="Consulta">Consulta: solo mira, para integraciones como n8n</option>
        </select>
      </div>
      <div>
        <label htmlFor="clave" className="etiqueta">
          Contraseña inicial
        </label>
        <input id="clave" name="clave" type="text" className="campo" required minLength={10} autoComplete="new-password" />
        <p className="ayuda">Al menos 10 caracteres. Pídele que la cambie en Mi cuenta al entrar.</p>
      </div>
      <button className="boton w-full" disabled={guardando}>
        {guardando ? "Creando…" : "Crear usuario"}
      </button>
    </form>
  );
}
