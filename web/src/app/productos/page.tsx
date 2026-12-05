import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { formatoSoles, UNIDADES } from "@/lib/formato";
import { FormularioProducto } from "./formulario";

export const metadata: Metadata = { title: "Productos" };

export default function Productos() {
  return (
    <>
      <Encabezado
        titulo="Productos"
        descripcion="Cambiar un precio no altera los comprobantes ya emitidos: cada uno guarda su propia copia."
      />
      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <Suspense fallback={<Cargando />}>
          <Tabla />
        </Suspense>
        <FormularioProducto />
      </div>
    </>
  );
}

async function Tabla() {
  const productos = await api.productos();
  return (
    <div className="tarjeta overflow-hidden">
      <table className="w-full text-sm">
        <thead className="border-b border-slate-200 bg-slate-50 text-left text-xs font-medium text-slate-500">
          <tr>
            <th className="px-4 py-2.5">Código</th>
            <th className="px-4 py-2.5">Descripción</th>
            <th className="px-4 py-2.5">Unidad</th>
            <th className="px-4 py-2.5 text-right">Valor (sin IGV)</th>
            <th className="px-4 py-2.5 text-right">Precio (con IGV)</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {productos.map((p) => (
            <tr key={p.id}>
              <td className="monto px-4 py-2.5 text-slate-600">{p.codigo}</td>
              <td className="px-4 py-2.5 font-medium text-slate-900">{p.descripcion}</td>
              <td className="px-4 py-2.5 text-slate-600">{UNIDADES[p.unidadMedida] ?? p.unidadMedida}</td>
              <td className="monto px-4 py-2.5 text-right whitespace-nowrap text-slate-600">S/ {p.valorUnitario.toFixed(4)}</td>
              <td className="monto px-4 py-2.5 text-right whitespace-nowrap font-medium">{formatoSoles(p.precioUnitario)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
