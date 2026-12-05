import type { Metadata } from "next";
import { Geist, Geist_Mono } from "next/font/google";
import { Suspense } from "react";
import { Enlaces, Navegacion } from "@/components/navegacion";
import { api } from "@/lib/api";
import "./globals.css";

const geistSans = Geist({ variable: "--font-geist-sans", subsets: ["latin"] });
const geistMono = Geist_Mono({ variable: "--font-geist-mono", subsets: ["latin"] });

export const metadata: Metadata = {
  title: { default: "Facturación electrónica", template: "%s · Facturación electrónica" },
  description: "Emisión de facturas y boletas electrónicas SUNAT",
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html lang="es" className={`${geistSans.variable} ${geistMono.variable} h-full antialiased`}>
      <body className="flex min-h-full">
        <aside className="sticky top-0 flex h-screen w-60 shrink-0 flex-col bg-marca-800 text-marca-100">
          <div className="border-b border-white/10 px-5 py-5">
            <p className="text-xs font-medium tracking-wider text-marca-100/60 uppercase">Facturación SUNAT</p>
            <Suspense fallback={<div className="mt-2 h-10 animate-pulse rounded bg-white/10" />}>
              <DatosEmisor />
            </Suspense>
          </div>
          <Suspense fallback={<Enlaces ruta="" />}>
            <Navegacion />
          </Suspense>
          <p className="mt-auto px-5 py-4 text-xs text-marca-100/50">Servicio beta de SUNAT · datos de prueba</p>
        </aside>
        <main className="min-w-0 flex-1 px-10 py-8">{children}</main>
      </body>
    </html>
  );
}

async function DatosEmisor() {
  const emisor = await api.emisor().catch(() => null);
  if (!emisor) return <p className="mt-1 text-sm text-red-200">API no disponible</p>;
  return (
    <div className="mt-1">
      <p className="truncate font-semibold text-white" title={emisor.razonSocial}>
        {emisor.nombreComercial}
      </p>
      <p className="monto text-xs text-marca-100/70">RUC {emisor.ruc}</p>
    </div>
  );
}
