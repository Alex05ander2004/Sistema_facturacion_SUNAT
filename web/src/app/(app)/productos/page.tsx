import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { AFECTACIONES, formatoMonto, MONEDAS, UNIDADES } from "@/lib/formato";
import { FormularioProducto } from "./formulario";

export const metadata: Metadata = { title: "Productos" };

export default function Productos() {
  return (
    <>
      <Encabezado
        titulo="Productos"
        descripcion="Cambiar un precio no altera los comprobantes ya emitidos: cada uno guarda su propia copia."
      />
      <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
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
    <div className="tarjeta overflow-x-auto">
      <table className="libro">
        <thead>
          <tr>
            <th>Código</th>
            <th>Descripción</th>
            <th>Unidad</th>
            <th>IGV</th>
            <th className="text-right">Valor (sin IGV)</th>
            <th className="text-right">Precio de venta</th>
          </tr>
        </thead>
        <tbody>
          {productos.map((p) => (
            <tr key={p.id}>
              <td className="monto whitespace-nowrap text-texto-suave">{p.codigo}</td>
              <td className="min-w-40 font-semibold text-texto">{p.descripcion}</td>
              <td className="text-texto-suave">{UNIDADES[p.unidadMedida] ?? p.unidadMedida}</td>
              <td className={p.afectacion === "Gravado" ? "text-texto-suave" : "font-semibold text-sello"}>
                {AFECTACIONES[p.afectacion].nombre}
              </td>
              <td className="monto text-right whitespace-nowrap text-texto-suave">{MONEDAS[p.moneda].simbolo} {p.valorUnitario.toFixed(4)}</td>
              <td className="monto text-right whitespace-nowrap font-semibold">{formatoMonto(p.precioUnitario, p.moneda)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
