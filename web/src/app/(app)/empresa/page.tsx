import type { Metadata } from "next";
import { Suspense } from "react";
import { Cargando, Encabezado } from "@/components/ui";
import { api } from "@/lib/api";
import { usuarioActual } from "@/lib/sesion";
import { formatoFecha, hoyEnLima } from "@/lib/formato";
import { FormularioCuenta } from "./formulario-cuenta";
import { FormularioTipoCambio } from "./formulario-tipo-cambio";

export const metadata: Metadata = { title: "Empresa" };

export default function Empresa() {
  return (
    <>
      <Encabezado
        titulo="Empresa"
        descripcion="Los datos que van impresos en cada comprobante, la cuenta para las detracciones y el tipo de cambio del día."
      />
      <Suspense fallback={<Cargando filas={5} />}>
        <Contenido />
      </Suspense>
    </>
  );
}

async function Contenido() {
  const [emisor, servicios, yo, tipoCambio] = await Promise.all([
    api.emisor(),
    api.detracciones(),
    usuarioActual(),
    api.tipoCambio(),
  ]);
  const esAdministrador = yo?.rol === "Administrador";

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
              En facturas de más de S/ 700 (en dólares, al tipo de cambio del
              día), el cliente deposita este porcentaje del total en soles en la
              cuenta de la empresa y paga el resto.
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

      <aside className="space-y-6">
        <section className="tarjeta space-y-4 p-5 text-[15px]">
          <div>
            <h2 className="font-bold text-texto">Cuenta de detracciones</h2>
            <p className="text-sm text-texto-suave">
              En el Banco de la Nación. Va impresa en cada factura con
              detracción.
            </p>
          </div>
          {esAdministrador ? (
            <FormularioCuenta cuenta={emisor.cuentaDetracciones} />
          ) : emisor.cuentaDetracciones ? (
            <p className="monto text-lg font-semibold text-texto">
              {emisor.cuentaDetracciones}
            </p>
          ) : (
            <p className="text-texto-suave">
              Sin registrar. Pídesela a un administrador para emitir facturas
              con detracción.
            </p>
          )}
        </section>

        <section className="tarjeta space-y-4 p-5 text-[15px]">
          <div>
            <h2 className="font-bold text-texto">Tipo de cambio del dólar</h2>
            <p className="text-sm text-texto-suave">
              Se guarda en cada comprobante en dólares. Con él se comparan los
              límites en soles y se calcula la detracción.
            </p>
          </div>
          {tipoCambio ? (
            <div>
              <dl className="grid grid-cols-2 gap-3">
                <div>
                  <dt className="text-sm text-texto-suave">Compra</dt>
                  <dd className="monto text-2xl font-bold text-texto">
                    {tipoCambio.compra.toFixed(3)}
                  </dd>
                </div>
                <div>
                  <dt className="text-sm text-texto-suave">Venta</dt>
                  <dd className="monto text-2xl font-bold text-texto">
                    {tipoCambio.venta.toFixed(3)}
                  </dd>
                </div>
              </dl>
              <p className="mt-2 text-[13px] text-texto-suave">
                {tipoCambio.origen === "Sunat"
                  ? "Publicado por SUNAT"
                  : "Registrado a mano"}{" "}
                para el{" "}
                <span className="monto">{formatoFecha(tipoCambio.fecha)}</span>
                {tipoCambio.fecha !== tipoCambio.vigente &&
                  "; es el último publicado y rige hasta que haya uno nuevo"}
                . Los comprobantes usan el de venta.
              </p>
            </div>
          ) : (
            <p className="text-texto-suave">
              No hay tipo de cambio de hoy: SUNAT no respondió y nadie lo
              registró.
              {!esAdministrador &&
                " Pídele a un administrador que lo registre."}
            </p>
          )}
          {esAdministrador && (
            <div className="border-t border-renglon-suave pt-4">
              <FormularioTipoCambio hoy={hoyEnLima()} />
            </div>
          )}
        </section>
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
