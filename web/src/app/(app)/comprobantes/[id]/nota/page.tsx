import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Aviso, Cargando } from "@/components/ui";
import { api, ErrorApi, type MotivoNota } from "@/lib/api";
import { ESTADOS, formatoFecha, MOTIVOS_NOTA, TIPOS_COMPROBANTE } from "@/lib/formato";
import { FormularioNota } from "./formulario";

export const metadata = { title: "Nota de crédito" };

export default function NuevaNota({ params, searchParams }: PageProps<"/comprobantes/[id]/nota">) {
  return (
    <Suspense fallback={<Cargando filas={6} />}>
      <Contenido params={params} searchParams={searchParams} />
    </Suspense>
  );
}

async function Contenido({ params, searchParams }: PageProps<"/comprobantes/[id]/nota">) {
  const { id } = await params;
  const { motivo } = await searchParams;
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

  // La nota va en la primera serie de notas con la misma letra: FC01 para facturas, BC01 para boletas.
  const serie = series.find((s) => s.tipo === "NotaCredito" && s.codigo[0] === c.numero[0]);

  return (
    <>
      <Link href={`/comprobantes/${c.id}`} className="enlace text-sm">
        Volver a {c.numero}
      </Link>
      <header className="mt-3 mb-7">
        <h1 className="text-[28px] leading-tight font-bold text-texto">
          Nota de crédito para <span className="numero text-numeradora">{c.numero}</span>
        </h1>
        <p className="mt-1 text-texto-suave">
          {TIPOS_COMPROBANTE[c.tipo].corto} del {formatoFecha(c.fechaEmision)} a {c.clienteRazonSocial}
        </p>
        <p className="text-texto-suave">La nota resta de este comprobante; el original no se modifica.</p>
      </header>

      {c.bajaEnCurso ? (
        <Aviso>{c.numero} tiene una comunicación de baja en curso; no admite notas mientras SUNAT no la resuelva.</Aviso>
      ) : c.estado !== "Aceptado" ? (
        <Aviso>
          Solo se emite una nota sobre un comprobante aceptado por SUNAT. {c.numero} está{" "}
          {ESTADOS[c.estado].etiqueta.toLowerCase()}.
        </Aviso>
      ) : !serie ? (
        <Aviso>No hay una serie de notas de crédito que empiece con {c.numero[0]}.</Aviso>
      ) : (
        <FormularioNota
          comprobante={c}
          serie={serie}
          porResumen={emisor.envioBoletas === "ResumenDiario" && c.numero.startsWith("B")}
          motivoInicial={typeof motivo === "string" && motivo in MOTIVOS_NOTA ? (motivo as MotivoNota) : undefined}
        />
      )}
    </>
  );
}
