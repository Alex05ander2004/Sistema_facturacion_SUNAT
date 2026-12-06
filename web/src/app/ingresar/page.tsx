import type { Metadata } from "next";
import { connection } from "next/server";
import { Suspense } from "react";
import { RecuadroRuc, SelloPruebas } from "@/components/sello";
import { api } from "@/lib/api";
import { FormularioIngreso } from "./formulario";

export const metadata: Metadata = { title: "Ingresar" };

/**
 * La pantalla de ingreso es una hoja de talonario: a la izquierda el talón con la fecha
 * estampada por la numeradora, una línea perforada, y a la derecha la hoja con el formulario.
 */
export default function Ingresar({ searchParams }: PageProps<"/ingresar">) {
  return (
    <main className="flex min-h-screen items-center justify-center px-4 py-10">
      <div className="grid w-full max-w-[52rem] overflow-hidden rounded-[4px] border border-renglon bg-hoja md:grid-cols-[15rem_1.5rem_1fr]">
        <section aria-label="Empresa" className="flex flex-col justify-between gap-8 bg-papel/50 p-7">
          <Suspense fallback={<div className="h-24" />}>
            <Talon />
          </Suspense>
          <SelloPruebas className="self-start" />
        </section>

        <div aria-hidden className="perforado hidden md:block" />
        <div aria-hidden className="perforado-horizontal h-6 md:hidden" />

        <section className="p-7 sm:p-10">
          <div className="mb-8 flex flex-wrap items-start justify-between gap-4">
            <div>
              <h1 className="text-[28px] leading-tight font-bold text-texto">Ingresa a tu cuenta</h1>
              <p className="mt-1.5 text-texto-suave">Usa el correo y la contraseña que te dio el administrador.</p>
            </div>
          </div>
          <Suspense>
            <Formulario searchParams={searchParams} />
          </Suspense>
        </section>
      </div>
    </main>
  );
}

async function Talon() {
  await connection();
  const emisor = await api.emisor().catch(() => null);
  const hoy = new Intl.DateTimeFormat("es-PE", {
    timeZone: "America/Lima",
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
  }).format(new Date());

  return (
    <div className="space-y-5">
      {emisor ? (
        <div className="space-y-2">
          <p className="text-lg leading-snug font-bold text-tinta">{emisor.nombreComercial}</p>
          <RecuadroRuc ruc={emisor.ruc}>Facturación electrónica</RecuadroRuc>
        </div>
      ) : (
        <p className="text-sm text-rechazado">La API de facturación no responde. Revisa que esté corriendo.</p>
      )}
      <div>
        <p className="text-sm text-texto-suave">Fecha de emisión de hoy</p>
        <p className="numero text-2xl font-bold text-numeradora">{hoy}</p>
      </div>
    </div>
  );
}

async function Formulario({ searchParams }: Pick<PageProps<"/ingresar">, "searchParams">) {
  const q = await searchParams;
  // Solo la demostración en Docker define estas variables: muestra la cuenta para entrar sin buscarla.
  const { DEMO_CORREO: correo, DEMO_CLAVE: clave } = process.env;
  return (
    <FormularioIngreso
      desde={typeof q.desde === "string" ? q.desde : "/"}
      vencida={q.vencida === "1"}
      demo={correo && clave ? { correo, clave } : undefined}
    />
  );
}
