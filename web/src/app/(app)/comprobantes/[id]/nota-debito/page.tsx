import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Aviso, Cargando } from "@/components/ui";
import { api, ErrorApi } from "@/lib/api";
import { ESTADOS, formatoFecha, TIPOS_COMPROBANTE } from "@/lib/formato";
import { FormularioNotaDebito } from "./formulario";

export const metadata = { title: "Nota de débito" };

export default function NuevaNotaDebito({ params }: PageProps<"/comprobantes/[id]/nota-debito">) {
  return (
    <Suspense fallback={<Cargando filas={6} />}>
      <Contenido params={params} />
    </Suspense>
  );
}

async function Contenido({ params }: Pick<PageProps<"/comprobantes/[id]/nota-debito">, "params">) {
  const { id } = await params;
  if (!/^\d+$/.test(id)) notFound();
  const [c, series, emisor] = await Promise.all([
    api.comprobante(Number(id)).catch((e) => {
      if (e instanceof ErrorApi && e.status === 404) notFound();
      throw e;
    }),
    api.series(),
    api.emisor(),
  ]);
  if (c.tipo !== "Factura" && c.tipo !== "Boleta") notFound();

  // Primera serie de notas de débito con la misma letra: FD01 para facturas, BD01 para boletas.
  const serie = series.find((s) => s.tipo === "NotaDebito" && s.codigo[0] === c.numero[0]);

  return (
    <>
      <Link href={`/comprobantes/${c.id}`} className="enlace text-sm">
        Volver a {c.numero}
      </Link>
      <header className="mt-3 mb-7">
        <h1 className="text-[28px] leading-tight font-bold text-texto">
          Nota de débito para <span className="numero text-numeradora">{c.numero}</span>
        </h1>
        <p className="mt-1 text-texto-suave">
          {TIPOS_COMPROBANTE[c.tipo].corto} del {formatoFecha(c.fechaEmision)} a {c.clienteRazonSocial}
        </p>
        <p className="text-texto-suave">La nota cobra conceptos que se suman a este comprobante; el original no se modifica.</p>
      </header>

      {c.bajaEnCurso ? (
        <Aviso>{c.numero} tiene una comunicación de baja en curso; no admite notas mientras SUNAT no la resuelva.</Aviso>
      ) : c.estado !== "Aceptado" ? (
        <Aviso>
          Solo se emite una nota sobre un comprobante aceptado por SUNAT. {c.numero} está{" "}
          {ESTADOS[c.estado].etiqueta.toLowerCase()}.
        </Aviso>
      ) : !serie ? (
        <Aviso>No hay una serie de notas de débito que empiece con {c.numero[0]}.</Aviso>
      ) : (
        <FormularioNotaDebito comprobanteId={c.id} serie={serie} moneda={c.moneda} porResumen={emisor.envioBoletas === "ResumenDiario" && c.numero.startsWith("B")} />
      )}
    </>
  );
}
