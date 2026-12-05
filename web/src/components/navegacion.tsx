"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

const ENLACES = [
  { href: "/", etiqueta: "Comprobantes", activo: (p: string) => p === "/" || p.startsWith("/comprobantes") },
  { href: "/emitir", etiqueta: "Emitir comprobante", activo: (p: string) => p.startsWith("/emitir") },
  { href: "/clientes", etiqueta: "Clientes", activo: (p: string) => p.startsWith("/clientes") },
  { href: "/productos", etiqueta: "Productos", activo: (p: string) => p.startsWith("/productos") },
];

/** Marca el enlace activo. La ruta solo se conoce en tiempo de ejecución: va dentro de <Suspense>. */
export function Navegacion() {
  return <Enlaces ruta={usePathname()} />;
}

/** Los mismos enlaces sin marcar ninguno: se muestran mientras se conoce la ruta. */
export function Enlaces({ ruta }: { ruta: string }) {
  return (
    <nav className="flex flex-col gap-0.5 px-3 py-4">
      {ENLACES.map((e) => {
        const activo = e.activo(ruta);
        return (
          <Link
            key={e.href}
            href={e.href}
            aria-current={activo ? "page" : undefined}
            className={`rounded-md px-3 py-2 text-sm transition ${
              activo ? "bg-white/12 font-medium text-white" : "text-marca-100/75 hover:bg-white/6 hover:text-white"
            }`}
          >
            {e.etiqueta}
          </Link>
        );
      })}
    </nav>
  );
}
