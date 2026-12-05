import { Suspense } from "react";
import { salir } from "@/app/acciones";
import { Enlaces, Navegacion } from "@/components/navegacion";
import { RecuadroRuc, SelloPruebas } from "@/components/sello";
import { api } from "@/lib/api";
import { usuarioActual } from "@/lib/sesion";

/**
 * Marco de las pantallas con sesión. La barra lateral es el talón del talonario:
 * su borde derecho está perforado y deja ver el papel de fondo por los agujeros.
 */
export default function MarcoAplicacion({ children }: LayoutProps<"/">) {
  return (
    <div className="flex min-h-screen flex-col lg:flex-row">
      <aside className="relative flex shrink-0 flex-col bg-hoja lg:sticky lg:top-0 lg:h-screen lg:w-64">
        <div aria-hidden className="perforado absolute inset-y-0 right-0 hidden w-3 translate-x-1/2 lg:block" />
        <div className="px-6 pt-6 pb-4">
          <Suspense fallback={<div className="h-16 animate-pulse rounded-[3px] bg-papel" />}>
            <DatosEmisor />
          </Suspense>
        </div>
        <Suspense fallback={<Enlaces ruta="" esAdministrador={false} />}>
          <Menu />
        </Suspense>
        <div aria-hidden className="perforado-horizontal absolute inset-x-0 bottom-0 h-3 translate-y-1/2 lg:hidden" />
        <div className="mt-auto hidden space-y-5 px-6 pb-6 lg:block">
          <SelloPruebas />
          <Suspense fallback={<div className="h-12" />}>
            <Cuenta />
          </Suspense>
        </div>
      </aside>
      <main className="min-w-0 flex-1 px-5 py-7 sm:px-8 lg:px-12 lg:py-10">
        <div className="mx-auto max-w-6xl">{children}</div>
      </main>
    </div>
  );
}

async function DatosEmisor() {
  const emisor = await api.emisor().catch(() => null);
  if (!emisor) return <p className="text-sm text-rechazado">La API no responde.</p>;
  return (
    <div className="space-y-2">
      <p className="text-lg leading-snug font-bold text-tinta" title={emisor.razonSocial}>
        {emisor.nombreComercial}
      </p>
      <RecuadroRuc ruc={emisor.ruc} />
    </div>
  );
}

async function Menu() {
  const usuario = await usuarioActual();
  return <Navegacion esAdministrador={usuario?.rol === "Administrador"} />;
}

async function Cuenta() {
  const usuario = await usuarioActual();
  if (!usuario) return null;
  return (
    <div className="border-t border-renglon pt-4 text-sm">
      <p className="truncate font-semibold text-texto" title={usuario.correo}>
        {usuario.nombre}
      </p>
      <p className="text-texto-suave">{usuario.rol}</p>
      <form action={salir} className="mt-2">
        <button className="enlace text-sm">Cerrar sesión</button>
      </form>
    </div>
  );
}
