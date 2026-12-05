import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { TIPOS_DOCUMENTO } from "@/lib/formato";
import { FormularioCliente } from "./formulario";

export const metadata: Metadata = { title: "Clientes" };

export default function Clientes() {
  return (
    <>
      <Encabezado titulo="Clientes" descripcion="Las facturas solo se emiten a clientes con RUC." />
      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <Suspense fallback={<Cargando />}>
          <Tabla />
        </Suspense>
        <FormularioCliente />
      </div>
    </>
  );
}

async function Tabla() {
  const clientes = await api.clientes();
  return (
    <div className="tarjeta overflow-hidden">
      <table className="w-full text-sm">
        <thead className="border-b border-slate-200 bg-slate-50 text-left text-xs font-medium text-slate-500">
          <tr>
            <th className="px-4 py-2.5">Nombre o razón social</th>
            <th className="px-4 py-2.5">Documento</th>
            <th className="px-4 py-2.5">Dirección</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {clientes.map((c) => (
            <tr key={c.id}>
              <td className="px-4 py-2.5 font-medium text-slate-900">{c.razonSocial}</td>
              <td className="monto px-4 py-2.5 text-slate-600">
                {c.tipoDocumento === "SinDocumento" ? (
                  <span className="text-slate-400">Sin documento</span>
                ) : (
                  `${TIPOS_DOCUMENTO[c.tipoDocumento]} ${c.numeroDocumento}`
                )}
              </td>
              <td className="px-4 py-2.5 text-slate-600">{c.direccion ?? <span className="text-slate-400">—</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
