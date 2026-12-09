import type { Metadata } from "next";
import { Suspense } from "react";
import { salir } from "@/app/acciones";
import { Encabezado } from "@/components/ui";
import { usuarioActual } from "@/lib/sesion";
import { FormularioClave } from "./formulario";

export const metadata: Metadata = { title: "Mi cuenta" };

export default function MiCuenta() {
  return (
    <>
      <Encabezado titulo="Mi cuenta" />
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,26rem)]">
        <Suspense fallback={<div className="tarjeta h-40" />}>
          <Datos />
        </Suspense>
        <FormularioClave />
      </div>
    </>
  );
}

async function Datos() {
  const u = await usuarioActual();
  if (!u) return null;
  return (
    <section className="tarjeta p-5">
      <dl className="grid gap-4 sm:grid-cols-2">
        <div>
          <dt className="etiqueta">Nombre</dt>
          <dd>{u.nombre}</dd>
        </div>
        <div>
          <dt className="etiqueta">Correo</dt>
          <dd>{u.correo}</dd>
        </div>
        <div>
          <dt className="etiqueta">Rol</dt>
          <dd>
            {u.rol === "Administrador"
              ? "Administrador: también gestiona usuarios"
              : u.rol === "Consulta"
                ? "Consulta: solo mira, no emite ni cambia nada"
                : "Operador"}
          </dd>
        </div>
        <div>
          <dt className="etiqueta">La sesión vence</dt>
          <dd className="monto">
            {new Intl.DateTimeFormat("es-PE", { dateStyle: "short", timeStyle: "short", timeZone: "America/Lima" }).format(
              new Date(u.exp * 1000),
            )}
          </dd>
        </div>
      </dl>
      <form action={salir} className="mt-6 border-t border-renglon-suave pt-4">
        <button className="boton-secundario">Cerrar sesión</button>
      </form>
    </section>
  );
}
