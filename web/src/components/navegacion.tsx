"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

type Enlace = {
  href: string;
  etiqueta: string;
  activo: (ruta: string) => boolean;
  soloAdministrador?: boolean;
};

const ENLACES: Enlace[] = [
  { href: "/", etiqueta: "Inicio", activo: (p) => p === "/" },
  {
    href: "/comprobantes",
    etiqueta: "Comprobantes",
    activo: (p) => p.startsWith("/comprobantes"),
  },
  {
    href: "/emitir",
    etiqueta: "Emitir comprobante",
    activo: (p) => p.startsWith("/emitir"),
  },
  {
    href: "/resumenes",
    etiqueta: "Resumen diario",
    activo: (p) => p.startsWith("/resumenes"),
  },
  {
    href: "/clientes",
    etiqueta: "Clientes",
    activo: (p) => p.startsWith("/clientes"),
  },
  {
    href: "/productos",
    etiqueta: "Productos",
    activo: (p) => p.startsWith("/productos"),
  },
  {
    href: "/usuarios",
    etiqueta: "Usuarios",
    activo: (p) => p.startsWith("/usuarios"),
    soloAdministrador: true,
  },
  {
    href: "/empresa",
    etiqueta: "Empresa",
    activo: (p) => p.startsWith("/empresa"),
  },
  {
    href: "/cuenta",
    etiqueta: "Mi cuenta",
    activo: (p) => p.startsWith("/cuenta"),
  },
];

/** Marca el enlace activo. La ruta solo se conoce en tiempo de ejecución: va dentro de <Suspense>. */
export function Navegacion({ esAdministrador }: { esAdministrador: boolean }) {
  return <Enlaces ruta={usePathname()} esAdministrador={esAdministrador} />;
}

/** La sección activa lleva una raya de tinta morada, como el trazo de un sello. */
export function Enlaces({
  ruta,
  esAdministrador,
}: {
  ruta: string;
  esAdministrador: boolean;
}) {
  return (
    <nav
      aria-label="Secciones"
      className="flex flex-wrap gap-x-1 px-3 pb-3 lg:flex-col lg:flex-nowrap lg:pb-0"
    >
      {ENLACES.filter((e) => esAdministrador || !e.soloAdministrador).map(
        (e) => {
          const activo = e.activo(ruta);
          return (
            <Link
              key={e.href}
              href={e.href}
              aria-current={activo ? "page" : undefined}
              className={`relative rounded-[3px] px-3 py-2 text-[15px] transition-colors focus-visible:outline-2 focus-visible:outline-sello ${
                activo
                  ? "font-bold text-tinta before:absolute before:inset-y-1.5 before:left-0 before:w-[3px] before:rounded-full before:bg-sello"
                  : "text-texto-suave hover:bg-papel hover:text-texto"
              }`}
            >
              {e.etiqueta}
            </Link>
          );
        },
      )}
    </nav>
  );
}
