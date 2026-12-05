import type { Metadata } from "next";
import { Suspense } from "react";
import { Aviso, Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { formatoFechaHora } from "@/lib/formato";
import { usuarioActual } from "@/lib/sesion";
import { BotonEstado } from "./boton-estado";
import { FormularioUsuario } from "./formulario";

export const metadata: Metadata = { title: "Usuarios" };

export default function Usuarios() {
  return (
    <>
      <Encabezado
        titulo="Usuarios"
        descripcion="Quién puede entrar al sistema. Desactivar una cuenta cierra sus sesiones al instante."
      />
      <Suspense fallback={<Cargando filas={4} />}>
        <Contenido />
      </Suspense>
    </>
  );
}

async function Contenido() {
  const yo = await usuarioActual();
  if (yo?.rol !== "Administrador") return <Aviso>Solo un administrador puede ver y gestionar los usuarios.</Aviso>;

  const usuarios = await api.usuarios();
  return (
    <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_20rem]">
      <div className="tarjeta overflow-x-auto">
        <table className="libro">
          <thead>
            <tr>
              <th>Nombre</th>
              <th>Rol</th>
              <th>Último ingreso</th>
              <th>Estado</th>
            </tr>
          </thead>
          <tbody>
            {usuarios.map((u) => (
              <tr key={u.id}>
                <td>
                  <span className="block font-semibold text-texto">
                    {u.nombre}
                    {u.id === yo.id && <span className="font-normal text-texto-suave"> (tú)</span>}
                  </span>
                  <span className="text-sm text-texto-suave">{u.correo}</span>
                </td>
                <td className="text-texto-suave">{u.rol}</td>
                <td className="monto text-texto-suave">
                  {u.ultimoIngreso ? formatoFechaHora(u.ultimoIngreso) : "Nunca"}
                </td>
                <td>
                  <div className="flex flex-col items-start gap-0.5">
                    <span className={u.activo ? "text-aceptado" : "text-texto-suave"}>
                      {u.activo ? "Activo" : "Desactivado"}
                    </span>
                    {u.id !== yo.id && <BotonEstado id={u.id} activo={u.activo} nombre={u.nombre} />}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <FormularioUsuario />
    </div>
  );
}
