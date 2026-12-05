"use client";

import { useState, useTransition } from "react";
import { cambiarEstadoUsuario } from "@/app/acciones";

export function BotonEstado({ id, activo, nombre }: { id: number; activo: boolean; nombre: string }) {
  const [error, setError] = useState<string>();
  const [cambiando, iniciar] = useTransition();

  const cambiar = () => {
    if (activo && !confirm(`¿Desactivar a ${nombre}? Su sesión se cerrará y no podrá entrar hasta que la actives.`)) return;
    iniciar(async () => setError((await cambiarEstadoUsuario(id, !activo))?.error));
  };

  return (
    <span>
      <button type="button" className="enlace text-sm whitespace-nowrap" disabled={cambiando} onClick={cambiar}>
        {cambiando ? "Guardando…" : activo ? "Desactivar" : "Activar"}
      </button>
      {error && <span className="block text-[13px] text-rechazado">{error}</span>}
    </span>
  );
}
