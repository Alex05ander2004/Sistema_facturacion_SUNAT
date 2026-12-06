import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { usuarioActual } from "@/lib/sesion";
import { FormularioCuenta } from "./formulario-cuenta";

export const metadata: Metadata = { title: "Empresa" };

export default function Empresa() {
  return (
    <>
      <Encabezado
        titulo="Empresa"
        descripcion="Los datos que van impresos en cada comprobante y la cuenta para las detracciones."
      />
      <Suspense fallback={<Cargando filas={5} />}>
        <Contenido />
      </Suspense>
    </>
  );
}

async function Contenido() {
  const [emisor, servicios, yo] = await Promise.all([
    api.emisor(),
    api.detracciones(),
    usuarioActual(),
  ]);

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] items-start gap-6 xl:grid-cols-[minmax(0,1fr)_22rem]">
      <div className="space-y-6">
        <section className="tarjeta grid gap-4 p-5 sm:grid-cols-2">
          <Dato etiqueta="Razón social" valor={emisor.razonSocial} />
          <Dato etiqueta="Nombre comercial" valor={emisor.nombreComercial} />
          <Dato etiqueta="RUC" valor={emisor.ruc} className="monto" />
          <Dato
            etiqueta="Domicilio fiscal"
            valor={`${emisor.direccion}, ${emisor.distrito}, ${emisor.provincia}, ${emisor.departamento}`}
          />
        </section>

        <section className="tarjeta overflow-x-auto">
          <div className="border-b border-renglon px-4 py-2.5">
            <h2 className="font-bold text-texto">
              Servicios sujetos a detracción
            </h2>
            <p className="text-sm text-texto-suave">
              En facturas en soles de más de S/ 700, el cliente deposita este
              porcentaje del total en la cuenta de la empresa y paga el resto.
            </p>
          </div>
          <table className="libro">
            <thead>
              <tr>
                <th>Código</th>
                <th>Servicio</th>
                <th className="text-right">Porcentaje</th>
              </tr>
            </thead>
            <tbody>
              {servicios.map((s) => (
                <tr key={s.codigo}>
                  <td className="monto text-texto-suave">{s.codigo}</td>
                  <td>{s.descripcion}</td>
                  <td className="monto text-right font-semibold">
                    {s.porcentaje} %
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      </div>

      <aside className="tarjeta space-y-4 p-5 text-[15px]">
        <div>
          <h2 className="font-bold text-texto">Cuenta de detracciones</h2>
          <p className="text-sm text-texto-suave">
            En el Banco de la Nación. Va impresa en cada factura con detracción.
          </p>
        </div>
        {yo?.rol === "Administrador" ? (
          <FormularioCuenta cuenta={emisor.cuentaDetracciones} />
        ) : emisor.cuentaDetracciones ? (
          <p className="monto text-lg font-semibold text-texto">
            {emisor.cuentaDetracciones}
          </p>
        ) : (
          <p className="text-texto-suave">
            Sin registrar. Pídesela a un administrador para emitir facturas con
            detracción.
          </p>
        )}
      </aside>
    </div>
  );
}

function Dato({
  etiqueta,
  valor,
  className = "",
}: {
  etiqueta: string;
  valor: string;
  className?: string;
}) {
  return (
    <div>
      <p className="etiqueta">{etiqueta}</p>
      <p className={`font-semibold text-texto ${className}`}>{valor}</p>
    </div>
  );
}
