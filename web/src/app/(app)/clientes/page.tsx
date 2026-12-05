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
      <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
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
    <div className="tarjeta overflow-x-auto">
      <table className="libro">
        <thead>
          <tr>
            <th>Nombre o razón social</th>
            <th>Documento</th>
            <th>Dirección</th>
          </tr>
        </thead>
        <tbody>
          {clientes.map((c) => (
            <tr key={c.id}>
              <td className="font-semibold text-texto">{c.razonSocial}</td>
              <td className="monto whitespace-nowrap text-texto-suave">
                {c.tipoDocumento === "SinDocumento" ? (
                  <span className="text-texto-suave">Sin documento</span>
                ) : (
                  `${TIPOS_DOCUMENTO[c.tipoDocumento]} ${c.numeroDocumento}`
                )}
              </td>
              <td className="text-texto-suave">{c.direccion ?? <span className="text-texto-suave">—</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
