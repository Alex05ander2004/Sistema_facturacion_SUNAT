import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Aviso, Cargando } from "@/components/ui";
import { api, ErrorApi } from "@/lib/api";
import { ESTADOS, formatoCredito, formatoFecha, formatoMonto, hoyEnLima, TIPOS_COMPROBANTE } from "@/lib/formato";
import { FormularioBaja } from "./formulario";

export const metadata = { title: "Dar de baja" };

export default function DarDeBaja({ params }: PageProps<"/comprobantes/[id]/baja">) {
  return (
    <Suspense fallback={<Cargando filas={5} />}>
      <Contenido params={params} />
    </Suspense>
  );
}

async function Contenido({ params }: Pick<PageProps<"/comprobantes/[id]/baja">, "params">) {
  const { id } = await params;
  if (!/^\d+$/.test(id)) notFound();
  const c = await api.comprobante(Number(id)).catch((e) => {
    if (e instanceof ErrorApi && e.status === 404) notFound();
    throw e;
  });

  const limite = c.fechaLimiteBaja;
  const vencido = hoyEnLima() > limite;
  // Las series B (boletas y sus notas) se anulan en el resumen diario; las F, con una comunicación de baja.
  const porResumen = c.numero.startsWith("B");
  const notasVigentes = c.notas.filter((n) => n.estado !== "Rechazado" && n.estado !== "Anulado");
  const nombre = TIPOS_COMPROBANTE[c.tipo].corto.toLowerCase();

  // Lo que impide la baja, en el orden en que la API lo revisaría.
  const impedimento =
    c.estado === "Anulado" ? (
      <>{c.numero} ya fue dado de baja.</>
    ) : c.estado !== "Aceptado" ? (
      <>
        Solo se da de baja un comprobante aceptado por SUNAT. {c.numero} está {ESTADOS[c.estado].etiqueta.toLowerCase()}.
      </>
    ) : c.bajaEnCurso ? (
      <>{c.numero} ya tiene una comunicación de baja en curso. Su resultado se ve en el comprobante.</>
    ) : vencido ? (
      <>
        El plazo para darlo de baja venció el {formatoFecha(limite)}. Anúlalo con una nota de crédito.
      </>
    ) : notasVigentes.length > 0 ? (
      <>
        {c.numero} tiene notas vigentes:{" "}
        {notasVigentes.map((n, i) => (
          <span key={n.id}>
            {i > 0 && ", "}
            <Link href={`/comprobantes/${n.id}`} className="numero font-bold underline underline-offset-3">
              {n.numero}
            </Link>
          </span>
        ))}
        . Da de baja primero esas notas.
      </>
    ) : null;

  return (
    <>
      <Link href={`/comprobantes/${c.id}`} className="enlace text-sm">
        Volver a {c.numero}
      </Link>
      <header className="mt-3 mb-7">
        <h1 className="text-[28px] leading-tight font-bold text-texto">
          Dar de baja <span className="numero text-numeradora">{c.numero}</span>
        </h1>
        <p className="mt-1 text-texto-suave">
          {TIPOS_COMPROBANTE[c.tipo].corto} del {formatoFecha(c.fechaEmision)} a {c.clienteRazonSocial}, por{" "}
          <span className="monto">{c.tipo === "NotaCredito" ? formatoCredito(c.total, c.moneda) : formatoMonto(c.total, c.moneda)}</span>
        </p>
      </header>

      {impedimento ? (
        <div className="max-w-[70ch]">
          <Aviso>{impedimento}</Aviso>
        </div>
      ) : (
        <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_360px]">
          <FormularioBaja comprobanteId={c.id} numero={c.numero} />
          <aside className="tarjeta space-y-3 p-5 text-[15px] text-texto-suave xl:self-start">
            <h2 className="font-bold text-texto">Qué pasa al darla de baja</h2>
            <p>
              SUNAT deja la {nombre} sin efecto, como si no se hubiera emitido. No hace falta una nota de crédito.
            </p>
            <p>
              El número <span className="numero font-semibold text-texto">{c.numero}</span> queda usado y no se vuelve a
              emitir. Si la venta sí ocurrió, emite un comprobante nuevo con los datos correctos.
            </p>
            <p>
              Hay plazo hasta el <span className="font-semibold text-texto">{formatoFecha(limite)}</span>, siete días
              calendario desde la emisión. Después solo cabe una nota de crédito.
            </p>
            <p>
              {porResumen
                ? "Va a SUNAT en un resumen diario con la boleta marcada como anulada. El motivo queda solo en el sistema: el resumen no lo lleva."
                : "Va a SUNAT en una comunicación de baja, con el motivo."}{" "}
              SUNAT la recibe, entrega un ticket y la resuelve en segundos; el sistema consulta el resultado.
            </p>
          </aside>
        </div>
      )}
    </>
  );
}
