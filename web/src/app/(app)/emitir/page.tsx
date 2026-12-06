import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { FormularioEmision } from "./formulario";

export const metadata: Metadata = { title: "Emitir comprobante" };

export default function Emitir() {
  return (
    <>
      <Encabezado
        titulo="Emitir comprobante"
        descripcion="El número se asigna al emitir. El IGV y los totales los calcula el sistema."
      />
      <Suspense fallback={<Cargando filas={4} />}>
        <Formulario />
      </Suspense>
    </>
  );
}

async function Formulario() {
  const [series, clientes, productos, emisor, servicios, tipoCambio] =
    await Promise.all([
      api.series(),
      api.clientes(),
      api.productos(),
      api.emisor(),
      api.detracciones(),
      api.tipoCambio(),
    ]);
  // Las notas de crédito y débito se emiten desde el comprobante que modifican, no desde aquí.
  const deVenta = series.filter(
    (s) => s.tipo === "Factura" || s.tipo === "Boleta",
  );
  return (
    <FormularioEmision
      series={deVenta}
      clientes={clientes}
      productos={productos}
      boletasPorResumen={emisor.envioBoletas === "ResumenDiario"}
      servicios={servicios}
      cuentaDetracciones={emisor.cuentaDetracciones}
      tipoCambio={tipoCambio}
    />
  );
}
