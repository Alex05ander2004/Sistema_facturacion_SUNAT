import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Cargando, EstadoSunat } from "@/components/ui";
import {
  api,
  type BajaDetalle,
  type ComprobanteDetalle,
  ErrorApi,
} from "@/lib/api";
import {
  AFECTACIONES,
  ESTADOS,
  ESTADOS_BAJA,
  formatoCredito,
  formatoFecha,
  formatoFechaHora,
  formatoMonto,
  hoyEnLima,
  plazoCuota,
  redondear,
  TIPOS_COMPROBANTE,
  TIPOS_DOCUMENTO,
  UNIDADES,
} from "@/lib/formato";
import { BotonCobro } from "./boton-cobro";
import { BotonConsultar } from "./boton-consultar";
import { BotonEnviar } from "./boton-enviar";
import { BotonProcesarBaja } from "./boton-procesar-baja";

export const metadata = { title: "Comprobante" };

async function cargar(id: string) {
  if (!/^\d+$/.test(id)) notFound();
  try {
    return await api.comprobante(Number(id));
  } catch (e) {
    if (e instanceof ErrorApi && e.status === 404) notFound();
    throw e;
  }
}

export default function DetalleComprobante({
  params,
}: PageProps<"/comprobantes/[id]">) {
  return (
    <>
      <Link href="/comprobantes" className="enlace text-sm">
        Volver a comprobantes
      </Link>
      <Suspense
        fallback={
          <div className="mt-4">
            <Cargando filas={8} />
          </div>
        }
      >
        <Detalle params={params} />
      </Suspense>
    </>
  );
}

async function Detalle({
  params,
}: Pick<PageProps<"/comprobantes/[id]">, "params">) {
  const c = await cargar((await params).id);
  const archivo = (tipo: string) => `/comprobantes/${c.id}/archivo/${tipo}`;
  // Una nota de crédito resta del comprobante que modifica: sus importes van en rojo entre paréntesis.
  const esCredito = c.tipo === "NotaCredito";
  const esNota = esCredito || c.tipo === "NotaDebito";
  const hayDevoluciones = c.lineas.some((l) => l.acreditado > 0);
  const bajaAceptada =
    c.estado === "Anulado"
      ? c.bajas.find((b) => b.estado === "Aceptada")
      : undefined;

  return (
    <>
      {/* El número va en rojo de numeradora, como en un talonario impreso. */}
      <header className="mt-3 mb-7 flex flex-wrap items-end gap-x-5 gap-y-2">
        <h1 className="leading-none">
          <span className="block text-lg font-semibold text-texto-suave">
            {TIPOS_COMPROBANTE[c.tipo].largo}
          </span>
          <span className="numero text-[40px] font-bold text-numeradora">
            {c.numero}
          </span>
        </h1>
        <div className="flex items-center gap-3 pb-1.5">
          <EstadoSunat estado={c.estado} />
          <span className="text-texto-suave">
            Emitida el {formatoFecha(c.fechaEmision)}
          </span>
        </div>
        {/* Dado de baja: el sello de "anulado" que se estampa sobre la hoja del talonario. */}
        {bajaAceptada && (
          <p className="sello-baja ml-auto">
            <span className="block text-lg leading-tight font-bold">
              Dada de baja
            </span>
            <span className="numero block text-[13px]">
              {bajaAceptada.identificador}, el{" "}
              {formatoFecha(bajaAceptada.fecha)}
            </span>
          </p>
        )}
      </header>

      <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <div className="space-y-6">
          <section className="tarjeta grid gap-4 p-5 sm:grid-cols-3">
            <Dato
              etiqueta="Cliente"
              valor={c.clienteRazonSocial}
              className="sm:col-span-2"
            />
            <Dato
              etiqueta="Documento"
              valor={
                c.clienteTipoDocumento === "SinDocumento"
                  ? "Sin documento"
                  : `${TIPOS_DOCUMENTO[c.clienteTipoDocumento]} ${c.clienteNumeroDocumento}`
              }
            />
          </section>

          {c.nota && <Modifica nota={c.nota} />}

          <section className="tarjeta overflow-x-auto">
            <table className="libro">
              <thead>
                <tr>
                  <th>Descripción</th>
                  <th className="text-right">
                    {esCredito ? "Cantidad acreditada" : "Cantidad"}
                  </th>
                  {hayDevoluciones && <th className="text-right">Devuelto</th>}
                  <th className="text-right">Precio unit.</th>
                  <th className="text-right">Valor venta</th>
                  <th className="text-right">IGV</th>
                </tr>
              </thead>
              <tbody>
                {c.lineas.map((l) => (
                  <tr key={l.orden}>
                    <td className="min-w-44">
                      {l.descripcion}
                      {l.codigo && (
                        <span className="block text-[13px] text-texto-suave">
                          {l.codigo}
                        </span>
                      )}
                      {l.afectacion !== "Gravado" && (
                        <span className="block text-[13px] text-sello">
                          {AFECTACIONES[l.afectacion].nombre}, sin IGV
                        </span>
                      )}
                      {l.gratuita && (
                        <span className="block text-[13px] text-sello">
                          De regalo, sin cobrar
                        </span>
                      )}
                    </td>
                    <td className="monto text-right whitespace-nowrap">
                      {l.cantidad}{" "}
                      <span className="text-[13px] text-texto-suave">
                        {UNIDADES[l.unidadMedida] ?? l.unidadMedida}
                      </span>
                    </td>
                    {hayDevoluciones && (
                      <td
                        className={`monto text-right whitespace-nowrap ${l.acreditado > 0 ? "text-numeradora" : "text-texto-suave"}`}
                      >
                        {l.acreditado > 0
                          ? l.acreditado === l.cantidad
                            ? "Todo"
                            : l.acreditado
                          : "—"}
                      </td>
                    )}
                    <td className="monto text-right whitespace-nowrap">
                      {l.gratuita ? (
                        <span className="text-sello">Gratis</span>
                      ) : (
                        formatoMonto(l.precioUnitario, c.moneda)
                      )}
                    </td>
                    <td
                      className={`monto text-right whitespace-nowrap ${l.gratuita ? "text-texto-suave" : ""}`}
                    >
                      {formatoMonto(l.valorVenta, c.moneda)}
                    </td>
                    <td
                      className={`monto text-right whitespace-nowrap ${l.gratuita ? "text-texto-suave" : ""}`}
                    >
                      {formatoMonto(l.igv, c.moneda)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <dl className="monto ml-auto w-72 space-y-1.5 border-t-[3px] border-double border-renglon px-4 py-3">
              <Total
                moneda={c.moneda}
                etiqueta="Op. gravada"
                valor={c.totalGravado}
              />
              {c.totalExonerado > 0 && (
                <Total
                  moneda={c.moneda}
                  etiqueta="Op. exonerada"
                  valor={c.totalExonerado}
                />
              )}
              {c.totalInafecto > 0 && (
                <Total
                  moneda={c.moneda}
                  etiqueta="Op. inafecta"
                  valor={c.totalInafecto}
                />
              )}
              <Total
                moneda={c.moneda}
                etiqueta="IGV (18%)"
                valor={c.totalIgv}
              />
              {c.totalGratuito > 0 && (
                <Total
                  moneda={c.moneda}
                  etiqueta="Op. gratuita"
                  valor={c.totalGratuito}
                />
              )}
              <Total
                moneda={c.moneda}
                etiqueta={
                  esCredito
                    ? "Importe acreditado"
                    : c.tipo === "NotaDebito"
                      ? "Importe a cobrar"
                      : "Importe total"
                }
                valor={c.total}
                fuerte
                credito={esCredito}
              />
              {c.tipoCambio !== null && (
                <p className="pt-1.5 text-right text-[13px] text-texto-suave">
                  Tipo de cambio {c.tipoCambio.toFixed(3)}: son{" "}
                  {formatoMonto(
                    Math.round(c.total * c.tipoCambio * 100) / 100,
                    "PEN",
                  )}
                </p>
              )}
            </dl>
          </section>

          {c.detraccion && <Detraccion d={c.detraccion} />}

          {c.formaPago === "Credito" && <Cuotas c={c} />}

          <section className="tarjeta overflow-x-auto">
            <h2 className="border-b border-renglon px-4 py-2.5 font-bold text-texto">
              Representación impresa
            </h2>
            <iframe
              src={archivo("pdf")}
              title={`PDF de ${c.numero}`}
              className="h-[720px] w-full bg-papel"
            />
          </section>
        </div>

        <aside className="space-y-6">
          <section className="tarjeta space-y-4 p-5">
            <h2 className="font-bold text-texto">Respuesta de SUNAT</h2>
            {c.porResumen ? (
              <PorResumen c={c} />
            ) : (
              <p className="text-sm text-texto-suave">
                {ESTADOS[c.estado].ayuda}
              </p>
            )}
            {c.sunat.descripcion && (
              <div className="rounded-[3px] border border-renglon-suave bg-papel/60 p-3 text-[15px]">
                {c.sunat.codigo && (
                  <span className="monto mr-1 font-semibold">
                    [{c.sunat.codigo}]
                  </span>
                )}
                {c.sunat.descripcion}
              </div>
            )}
            {c.sunat.observaciones.length > 0 && (
              <div>
                <p className="etiqueta">Observaciones</p>
                <ul className="list-disc space-y-1 pl-5 text-sm text-pendiente">
                  {c.sunat.observaciones.map((o) => (
                    <li key={o}>{o}</li>
                  ))}
                </ul>
              </div>
            )}
            <dl className="space-y-1 text-sm text-texto-suave">
              {!c.porResumen && (
                <div>Intentos de envío: {c.sunat.intentos}</div>
              )}
              {c.sunat.fechaRespuesta && (
                <div>
                  Último intento: {formatoFechaHora(c.sunat.fechaRespuesta)}
                </div>
              )}
              {c.sunat.proximoIntento && (
                <div>
                  Próximo reintento: {formatoFechaHora(c.sunat.proximoIntento)}
                </div>
              )}
            </dl>
            {c.estado === "Pendiente" && !c.porResumen && (
              <BotonEnviar id={c.id} />
            )}
            {/* SUNAT responde la consulta para facturas y sus notas: las que van en serie F. */}
            {c.numero.startsWith("F") &&
              (c.estado === "Error" ||
                (c.estado === "Pendiente" && c.sunat.intentos > 0)) && (
                <BotonConsultar id={c.id} />
              )}
          </section>

          {!esNota && (c.estado === "Aceptado" || c.notas.length > 0) && (
            <Notas c={c} />
          )}

          {(c.estado === "Aceptado" || c.bajas.length > 0) && <Baja c={c} />}

          <section className="tarjeta space-y-3 p-5">
            <h2 className="font-bold text-texto">Archivos</h2>
            <div className="flex flex-col gap-2">
              <a
                className="boton-secundario justify-start"
                href={archivo("pdf")}
                target="_blank"
              >
                PDF (representación impresa)
              </a>
              <a
                className="boton-secundario justify-start"
                href={archivo("xml")}
                download
              >
                XML firmado
              </a>
              {c.sunat.tieneCdr && (
                <a
                  className="boton-secundario justify-start"
                  href={archivo("cdr")}
                  download
                >
                  CDR de SUNAT (ZIP)
                </a>
              )}
            </div>
            {c.hashFirma && (
              <p className="text-[13px] break-all text-texto-suave">
                <span className="font-semibold text-texto-suave">
                  Valor resumen:
                </span>{" "}
                {c.hashFirma}
              </p>
            )}
          </section>
        </aside>
      </div>
    </>
  );
}

/** Boleta o nota que se informa en el resumen diario: en cuál va o fue, y hasta cuándo hay plazo. */
function PorResumen({ c }: { c: ComprobanteDetalle }) {
  // Siete días calendario desde la emisión, igual que para darla de baja.
  const limite = c.fechaLimiteBaja;
  const porInformar =
    !c.resumenEnCurso && (c.estado === "Pendiente" || c.estado === "Error");
  return (
    <div className="space-y-3 text-sm">
      <p className="text-texto-suave">
        {porInformar ? (
          <>
            Se informa a SUNAT en el resumen diario de las boletas del{" "}
            {formatoFecha(c.fechaEmision)}, no por su cuenta. Hay plazo hasta el{" "}
            <span className="font-semibold text-texto">
              {formatoFecha(limite)}
            </span>
            .
          </>
        ) : c.resumenEnCurso ? (
          "Va en un resumen diario que SUNAT está procesando."
        ) : (
          "Se informó a SUNAT en el resumen diario de su fecha."
        )}
      </p>
      {c.resumenes.length > 0 && (
        <ul className="space-y-1">
          {c.resumenes.map((r) => (
            <li
              key={r.id}
              className="flex items-baseline justify-between gap-3"
            >
              <Link
                href={`/resumenes/${r.id}`}
                className="numero font-bold text-tinta underline decoration-tinta/25 underline-offset-3 hover:decoration-tinta"
              >
                {r.identificador}
              </Link>
              <span className={`font-bold ${ESTADOS_BAJA[r.estado].clase}`}>
                {ESTADOS_BAJA[r.estado].etiqueta}
              </span>
            </li>
          ))}
        </ul>
      )}
      {porInformar && (
        <Link href="/resumenes" className="boton-secundario w-full">
          Ir al resumen diario
        </Link>
      )}
    </div>
  );
}

/** Factura sujeta al SPOT: el cliente deposita el monto en la cuenta del Banco de la Nación y paga el resto. */
function Detraccion({
  d,
}: {
  d: NonNullable<ComprobanteDetalle["detraccion"]>;
}) {
  return (
    <section className="tarjeta space-y-4 border-l-4 border-l-tinta p-5">
      <div>
        <h2 className="font-bold text-texto">Operación sujeta a detracción</h2>
        <p className="text-sm text-texto-suave">
          El cliente deposita la detracción en el Banco de la Nación y paga el
          resto de la factura.
        </p>
      </div>
      <div className="grid gap-4 sm:grid-cols-[minmax(0,2fr)_auto_auto_minmax(0,1.3fr)]">
        <Dato etiqueta="Servicio" valor={`${d.codigo} ${d.descripcion}`} />
        <Dato etiqueta="Porcentaje" valor={`${d.porcentaje} %`} />
        <Dato
          etiqueta="Monto"
          valor={formatoMonto(d.monto)}
          className="monto"
        />
        <Dato etiqueta="Cuenta" valor={d.cuenta} className="monto" />
      </div>
    </section>
  );
}

/**
 * Factura al crédito: su cronograma vigente y, por cuota, si ya se cobró. Las cuotas son de la factura o del
 * último ajuste (nota motivo 13); las notas de crédito rebajan lo que falta cobrar desde la última cuota. En un
 * ajuste, las cuotas que informa. Los cobros solo los lleva el sistema.
 */
function Cuotas({ c }: { c: ComprobanteDetalle }) {
  const hoy = hoyEnLima();
  const esAjuste = c.tipo === "NotaCredito";
  const sinCobro = c.estado === "Rechazado" || c.estado === "Anulado";
  const conAcciones = !esAjuste && !sinCobro;
  const documentos = new Set(c.cuotas.map((q) => q.comprobanteId));
  // La primera cuota que rige es la primera del último documento: la factura o su ajuste.
  const vigente = c.cuotas.at(-1)?.comprobanteId;
  const cuotasVigentes = c.cuotas.filter(
    (q) => q.comprobanteId === vigente,
  ).length;

  return (
    <section className="tarjeta overflow-x-auto">
      <div className="flex flex-wrap items-baseline justify-between gap-x-6 gap-y-1 border-b border-renglon px-4 py-3">
        <div>
          <h2 className="font-bold text-texto">
            {esAjuste ? "Nuevo cronograma" : "Al crédito"} en{" "}
            {esAjuste ? c.cuotas.length : cuotasVigentes}{" "}
            {(esAjuste ? c.cuotas.length : cuotasVigentes) === 1
              ? "cuota"
              : "cuotas"}
          </h2>
          <p className="text-sm text-texto-suave">
            {esAjuste
              ? `Reemplaza las cuotas sin cobrar de ${c.nota?.referenciaNumero ?? "la factura"}. Los cobros se registran desde la factura.`
              : sinCobro
                ? `La factura fue ${c.estado === "Rechazado" ? "rechazada" : "dada de baja"}: no hay nada que cobrar.`
                : vigente !== undefined && vigente !== c.id
                  ? `Rigen las cuotas de la nota ${c.cuotas.at(-1)?.documento}, que reemplazó a las anteriores; las cobradas antes quedan como historia.`
                  : c.detraccion
                    ? "Las cuotas suman el total menos la detracción, que el cliente deposita aparte."
                    : "Marca cada cuota cuando el cliente la pague; SUNAT no recibe los cobros."}
          </p>
        </div>
        {conAcciones && (
          <div className="text-right text-sm text-texto-suave">
            <p>
              Falta cobrar{" "}
              <span className="monto text-lg font-bold text-texto">
                {formatoMonto(c.porCobrar, c.moneda)}
              </span>{" "}
              de{" "}
              <span className="monto">
                {formatoMonto(c.montoPendiente, c.moneda)}
              </span>
            </p>
            {c.estado === "Aceptado" && c.porCobrar > 0 && (
              <Link
                href={`/comprobantes/${c.id}/nota?motivo=AjusteCuotas`}
                className="enlace"
              >
                Cambiar cuotas o fechas
              </Link>
            )}
          </div>
        )}
      </div>
      <table className="libro">
        <thead>
          <tr>
            <th>Cuota</th>
            <th>Vence</th>
            <th className="text-right">Monto</th>
            <th>Cobro</th>
            {conAcciones && (
              <th>
                <span className="sr-only">Acción</span>
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {c.cuotas.map((q) => {
            const plazo = plazoCuota(q.vencimiento, hoy);
            const rige = q.comprobanteId === vigente;
            const cubierta = !q.fechaCobro && q.porCobrar < q.monto;
            return (
              <tr key={`${q.comprobanteId}-${q.numero}`}>
                <td className="whitespace-nowrap">
                  <span className="numero text-texto-suave">
                    {String(q.numero).padStart(3, "0")}
                  </span>
                  {(documentos.size > 1 || vigente !== c.id) && !esAjuste && (
                    <span className="numero block text-[13px] text-numeradora">
                      {q.documento}
                    </span>
                  )}
                </td>
                <td className="monto whitespace-nowrap">
                  {formatoFecha(q.vencimiento)}
                </td>
                <td className="monto text-right whitespace-nowrap">
                  <span
                    className={
                      cubierta
                        ? "text-texto-suave line-through"
                        : "font-semibold"
                    }
                  >
                    {formatoMonto(q.monto, c.moneda)}
                  </span>
                  {cubierta && q.porCobrar > 0 && (
                    <span className="block font-semibold">
                      {formatoMonto(q.porCobrar, c.moneda)}
                    </span>
                  )}
                </td>
                <td className="text-sm">
                  {q.fechaCobro ? (
                    <span className="font-semibold text-aceptado">
                      Cobrada el {formatoFecha(q.fechaCobro)}
                    </span>
                  ) : sinCobro || esAjuste ? (
                    <span className="text-texto-suave">
                      {sinCobro ? "Sin efecto" : "Por cobrar"}
                    </span>
                  ) : q.porCobrar === 0 ? (
                    <span className="text-texto-suave">
                      Sin saldo: la cubrió una nota de crédito
                    </span>
                  ) : (
                    <>
                      <span
                        className={
                          plazo.vencida
                            ? "font-semibold text-numeradora"
                            : "text-texto-suave"
                        }
                      >
                        {plazo.texto}
                      </span>
                      {cubierta && (
                        <span className="block text-[13px] text-texto-suave">
                          Una nota de crédito rebajó{" "}
                          {formatoMonto(q.monto - q.porCobrar, c.moneda)}
                        </span>
                      )}
                    </>
                  )}
                </td>
                {conAcciones && (
                  <td className="w-40">
                    {rige && (q.fechaCobro || q.porCobrar > 0) && (
                      <BotonCobro
                        id={q.comprobanteId}
                        numero={q.numero}
                        cobrada={q.fechaCobro !== null}
                      />
                    )}
                  </td>
                )}
              </tr>
            );
          })}
        </tbody>
      </table>
    </section>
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
    <div className={className}>
      <p className="etiqueta">{etiqueta}</p>
      <p className="font-semibold text-texto">{valor}</p>
    </div>
  );
}

function Total({
  etiqueta,
  valor,
  fuerte = false,
  credito = false,
  moneda,
}: {
  etiqueta: string;
  valor: number;
  moneda: string;
  fuerte?: boolean;
  credito?: boolean;
}) {
  return (
    <div
      className={`flex justify-between ${fuerte ? "pt-1.5 text-[17px] font-bold text-texto" : "text-texto-suave"}`}
    >
      <dt>{etiqueta}</dt>
      <dd
        className={`${fuerte ? "total-final" : ""} ${credito ? "text-numeradora" : ""}`}
      >
        {credito ? formatoCredito(valor, moneda) : formatoMonto(valor, moneda)}
      </dd>
    </div>
  );
}

/** En una nota: el comprobante que modifica, como el talón que remite a otra hoja del talonario. */
function Modifica({ nota }: { nota: NonNullable<ComprobanteDetalle["nota"]> }) {
  return (
    <section className="tarjeta grid gap-4 border-l-4 border-l-sello p-5 sm:grid-cols-[auto_minmax(0,1fr)]">
      <div>
        <p className="etiqueta">Modifica a</p>
        <Link
          href={`/comprobantes/${nota.referenciaId}`}
          className="numero text-2xl font-bold text-numeradora underline decoration-numeradora/30 underline-offset-4 hover:decoration-numeradora"
        >
          {nota.referenciaNumero}
        </Link>
        <p className="text-sm text-texto-suave">
          {TIPOS_COMPROBANTE[nota.referenciaTipo].corto} del{" "}
          {formatoFecha(nota.referenciaFecha)}
        </p>
      </div>
      <div className="sm:border-l sm:border-renglon-suave sm:pl-5">
        <p className="etiqueta">Motivo</p>
        <p className="font-semibold text-texto">
          <span className="numero mr-2 rounded-[3px] border border-sello/40 px-1.5 py-0.5 text-sm text-sello">
            {nota.motivoCodigo}
          </span>
          {nota.motivoDescripcion}
        </p>
        <p className="mt-2 text-[15px] text-texto-suave">{nota.sustento}</p>
      </div>
    </section>
  );
}

/**
 * Notas emitidas sobre una factura o boleta, asentadas como en un libro: el total del comprobante,
 * cada débito sumando, cada crédito en rojo entre paréntesis y el saldo con doble raya.
 * Las rechazadas por SUNAT no cuentan.
 */
function Notas({ c }: { c: ComprobanteDetalle }) {
  const vigentes = c.notas.filter(
    (n) => n.estado !== "Rechazado" && n.estado !== "Anulado",
  );
  const signo = (tipo: string) => (tipo === "NotaCredito" ? -1 : 1);
  const saldo = redondear(
    vigentes.reduce((s, n) => s + signo(n.tipo) * n.total, c.total),
  );
  const quedaPorDevolver = c.lineas.some((l) => l.cantidad > l.acreditado);

  return (
    <section className="tarjeta space-y-4 p-5">
      <h2 className="font-bold text-texto">Notas de crédito y débito</h2>
      {c.notas.length === 0 ? (
        <p className="text-sm text-texto-suave">
          La factura o boleta no se edita. Si el cliente devuelve productos o la
          venta se anula, emite una nota de crédito; si hay que cobrar algo más,
          como intereses por mora, una de débito.
        </p>
      ) : (
        <dl className="monto space-y-2 text-[15px]">
          <div className="flex justify-between text-texto-suave">
            <dt>{TIPOS_COMPROBANTE[c.tipo].corto}</dt>
            <dd>{formatoMonto(c.total, c.moneda)}</dd>
          </div>
          {c.notas.map((n) => {
            const credito = n.tipo === "NotaCredito";
            return (
              <div
                key={n.id}
                className="flex items-start justify-between gap-3"
              >
                <dt>
                  <Link
                    href={`/comprobantes/${n.id}`}
                    className="numero font-bold text-tinta underline decoration-tinta/25 underline-offset-3 hover:decoration-tinta"
                  >
                    {n.numero}
                  </Link>
                  <span className="block text-[13px] text-texto-suave">
                    {n.motivoDescripcion}
                    {n.estado !== "Aceptado" &&
                      `, ${ESTADOS[n.estado].etiqueta.toLowerCase()}`}
                  </span>
                </dt>
                <dd
                  className={
                    n.estado === "Rechazado" || n.estado === "Anulado"
                      ? "text-texto-suave line-through"
                      : credito
                        ? "text-numeradora"
                        : "text-texto"
                  }
                >
                  <span className="sr-only">
                    {credito ? "Resta " : "Suma "}
                  </span>
                  {credito
                    ? formatoCredito(n.total, c.moneda)
                    : `+ ${formatoMonto(n.total, c.moneda)}`}
                </dd>
              </div>
            );
          })}
          <div className="flex justify-between border-t border-renglon pt-2 font-bold text-texto">
            <dt>Saldo</dt>
            <dd className="total-final">{formatoMonto(saldo, c.moneda)}</dd>
          </div>
        </dl>
      )}
      {c.estado === "Aceptado" && !c.bajaEnCurso && (
        <div className="space-y-2">
          {quedaPorDevolver ? (
            <Link
              href={`/comprobantes/${c.id}/nota`}
              className="boton-secundario w-full"
            >
              Emitir nota de crédito
            </Link>
          ) : (
            <p className="text-sm text-texto-suave">
              Todo lo vendido ya fue acreditado.
            </p>
          )}
          <Link
            href={`/comprobantes/${c.id}/nota-debito`}
            className="boton-secundario w-full"
          >
            Emitir nota de débito
          </Link>
        </div>
      )}
    </section>
  );
}

/**
 * Baja ante SUNAT: el historial de las enviadas (una rechazada deja intentar de nuevo) y, si todavía
 * se puede, el acceso para darla de baja. Las facturas van en una comunicación de baja; las boletas,
 * en un resumen diario.
 */
function Baja({ c }: { c: ComprobanteDetalle }) {
  const limite = c.fechaLimiteBaja;
  const vencido = hoyEnLima() > limite;
  const conNotas = c.notas.some(
    (n) => n.estado !== "Rechazado" && n.estado !== "Anulado",
  );
  const nombre = TIPOS_COMPROBANTE[c.tipo].corto.toLowerCase();

  return (
    <section className="tarjeta space-y-4 p-5">
      <h2 className="font-bold text-texto">Baja ante SUNAT</h2>
      {c.bajas.map((b) => (
        <RegistroBaja key={b.id} b={b} />
      ))}
      {c.estado === "Aceptado" && !c.bajaEnCurso && (
        <div
          className={`space-y-3 ${c.bajas.length > 0 ? "border-t border-renglon-suave pt-4" : ""}`}
        >
          {vencido ? (
            <p className="text-sm text-texto-suave">
              El plazo para darla de baja venció el {formatoFecha(limite)}. Para
              anularla, emite una nota de crédito.
            </p>
          ) : conNotas ? (
            <p className="text-sm text-texto-suave">
              Tiene notas vigentes. Para darla de baja, primero da de baja cada
              nota desde su propia página.
            </p>
          ) : (
            <>
              <p className="text-sm text-texto-suave">
                Si esta {nombre} no debió emitirse, puedes darla de baja ante
                SUNAT hasta el{" "}
                <span className="font-semibold text-texto">
                  {formatoFecha(limite)}
                </span>
                .
              </p>
              <Link
                href={`/comprobantes/${c.id}/baja`}
                className="boton-secundario w-full border-numeradora/40 text-numeradora hover:border-numeradora"
              >
                Dar de baja
              </Link>
            </>
          )}
        </div>
      )}
    </section>
  );
}

function RegistroBaja({ b }: { b: BajaDetalle }) {
  const estado = ESTADOS_BAJA[b.estado];
  const enCurso = b.estado === "Pendiente" || b.estado === "EnProceso";
  return (
    <div className="space-y-2 text-[15px]">
      <div className="flex items-baseline justify-between gap-3">
        <a
          href={`/bajas/${b.id}/xml`}
          download
          className="numero font-bold text-tinta underline decoration-tinta/25 underline-offset-3 hover:decoration-tinta"
        >
          {b.identificador}
        </a>
        <span className={`text-sm font-bold ${estado.clase}`}>
          {estado.etiqueta}
        </span>
      </div>
      <p className="text-[13px] text-texto-suave">
        {b.medio === "ResumenDiario"
          ? "Resumen diario, con el comprobante anulado"
          : "Comunicación de baja"}
      </p>
      <p className="text-texto">{b.motivo}</p>
      {b.descripcion && (
        <p className="rounded-[3px] border border-renglon-suave bg-papel/60 p-2.5 text-sm">
          {b.codigo && (
            <span className="monto mr-1 font-semibold">[{b.codigo}]</span>
          )}
          {b.descripcion}
        </p>
      )}
      <dl className="space-y-0.5 text-[13px] text-texto-suave">
        {b.ticket && <div>Ticket {b.ticket}</div>}
        {b.fechaRespuesta && (
          <div>Última respuesta: {formatoFechaHora(b.fechaRespuesta)}</div>
        )}
        {b.proximoIntento && enCurso && (
          <div>
            Próxima consulta automática: {formatoFechaHora(b.proximoIntento)}
          </div>
        )}
      </dl>
      {b.tieneCdr && (
        <a href={`/bajas/${b.id}/cdr`} download className="enlace text-sm">
          Constancia de SUNAT (ZIP)
        </a>
      )}
      {enCurso && (
        <BotonProcesarBaja id={b.id} pendiente={b.estado === "Pendiente"} />
      )}
    </div>
  );
}
