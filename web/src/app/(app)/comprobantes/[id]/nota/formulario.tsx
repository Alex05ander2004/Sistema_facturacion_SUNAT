"use client";

import Link from "next/link";
import { useId, useMemo, useState, useTransition } from "react";
import { emitirNotaCredito } from "@/app/acciones";
import { EditorCuotas, useCuotas } from "@/components/editor-cuotas";
import { Aviso } from "@/components/ui";
import type { Afectacion, ComprobanteDetalle, MotivoNota, Serie } from "@/lib/api";
import {
  formatoCredito,
  formatoFecha,
  formatoMonto,
  hoyEnLima,
  MONEDAS,
  montosLinea,
  MOTIVOS_NOTA,
  redondear,
  TASA_IGV,
  UNIDADES,
} from "@/lib/formato";

/** Igual que el backend (Comprobante.LargoMaximoSustento). */
const LARGO_SUSTENTO = 250;

const numero = (texto: string) => Number(texto.replace(",", "."));

/** Un importe válido: mayor que cero y con dos decimales como máximo. */
const importeValido = (n: number) => n > 0 && Math.abs(n * 100 - Math.round(n * 100)) < 1e-9;

/**
 * Igual que el backend (ComprobanteLinea.Descuento): el valor sin IGV se redondea y el IGV es la diferencia,
 * así la nota acredita exactamente el importe escrito.
 */
const partirImporte = (importe: number, afectacion: Afectacion) => {
  if (afectacion !== "Gravado") return { valorVenta: importe, igv: 0 };
  const valorVenta = redondear(importe / (1 + TASA_IGV));
  return { valorVenta, igv: redondear(importe - valorVenta) };
};

const PLACEHOLDER_SUSTENTO: Record<"devolucion" | "descuento" | "ajuste", string> = {
  devolucion: "Por ejemplo: el cliente devolvió un café por llegar frío.",
  descuento: "Por ejemplo: descuento por pronto pago acordado con el cliente.",
  ajuste: "Por ejemplo: el cliente pidió pagar lo que falta en tres cuotas desde febrero.",
};

export function FormularioNota({
  comprobante: c,
  serie,
  porResumen,
  motivoInicial,
}: {
  comprobante: ComprobanteDetalle;
  serie: Serie;
  /** La nota va en el resumen diario: no se envía al emitir. */
  porResumen: boolean;
  /** El que viene elegido, si se puede usar: el detalle de una factura al crédito enlaza al ajuste de cuotas. */
  motivoInicial?: MotivoNota;
}) {
  const idBase = useId();
  // Solo las notas de crédito vigentes restan; una de débito no cambia lo vendido, y un ajuste de cuotas tampoco.
  const vigentes = c.notas.filter(
    (n) =>
      n.tipo === "NotaCredito" && n.motivo !== "AjusteCuotas" && n.estado !== "Rechazado" && n.estado !== "Anulado",
  );
  const tieneNotas = vigentes.length > 0;
  const saldo = redondear(c.total - vigentes.reduce((s, n) => s + n.total, 0));
  // El ajuste de cuotas solo cabe en una factura al crédito a la que aún le falta cobrar algo.
  const admiteAjuste = c.formaPago === "Credito" && c.porCobrar > 0;
  const motivos = (Object.keys(MOTIVOS_NOTA) as MotivoNota[]).filter(
    (m) => (!MOTIVOS_NOTA[m].soloFactura || c.tipo === "Factura") && (m !== "AjusteCuotas" || admiteAjuste),
  );

  const [motivo, setMotivo] = useState<MotivoNota>(
    motivoInicial && motivos.includes(motivoInicial)
      ? motivoInicial
      : tieneNotas
        ? "DevolucionPorItem"
        : "AnulacionOperacion",
  );
  const hoy = useMemo(() => hoyEnLima(), []);
  // El nuevo cronograma parte del vigente: lo que falta cobrar de cada cuota, con su vencimiento.
  const pendientes = c.cuotas.filter((q) => q.porCobrar > 0);
  const cuotas = useCuotas(
    c.porCobrar,
    hoy,
    pendientes.map((q) => ({ monto: q.porCobrar, vencimiento: q.vencimiento })),
  );
  // Lo que se escribe por línea, como texto: cantidad a devolver o importe a descontar. Vacío: esa línea no va.
  const [cantidades, setCantidades] = useState<Record<number, string>>({});
  const [importes, setImportes] = useState<Record<number, string>>({});
  const [importeGlobal, setImporteGlobal] = useState("");
  const [sustento, setSustento] = useState("");
  const [enviarAhora, setEnviarAhora] = useState(true);
  const [error, setError] = useState<string>();
  const [emitiendo, iniciar] = useTransition();

  const ajuste = motivo === "AjusteCuotas";
  const porItem = motivo === "DevolucionPorItem";
  const descuentoItem = motivo === "DescuentoPorItem";
  const descuentoGlobal = motivo === "DescuentoGlobal";
  const esDescuento = descuentoItem || descuentoGlobal;
  // El descuento global va con la afectación de las líneas; si mezclan, el backend pide descontar por ítem.
  // Lo entregado gratis no se cobró: no cuenta para el descuento global.
  const cobradas = c.lineas.filter((l) => !l.gratuita);
  const afectacionGlobal = cobradas[0]?.afectacion ?? "Gravado";
  // Igual que el backend: el descuento global no reparte entre afectaciones distintas.
  const afectacionesMezcladas = new Set(cobradas.map((l) => l.afectacion)).size > 1;

  const calculo = useMemo(() => {
    const filas = c.lineas.map((l) => {
      const disponible = redondear((l.cantidad - l.acreditado) * 10000) / 10000;
      // De una línea gratuita no queda importe por acreditar: no se cobró.
      const queda = l.gratuita ? 0 : redondear(l.valorVenta + l.igv - l.valorAcreditado - l.igvAcreditado);
      if (descuentoItem) {
        const importe = numero(importes[l.orden] ?? "") || 0;
        return { linea: l, disponible, queda, cantidad: 0, importe, ...partirImporte(importe, l.afectacion) };
      }
      if (descuentoGlobal || ajuste) return { linea: l, disponible, queda, cantidad: 0, importe: 0, valorVenta: 0, igv: 0 };
      const cantidad = porItem ? numero(cantidades[l.orden] ?? "") || 0 : l.cantidad;
      // Devolver lo que se regaló no acredita importe.
      if (l.gratuita) return { linea: l, disponible, queda, cantidad, importe: 0, valorVenta: 0, igv: 0 };
      // Igual que el backend: lo último que queda de una línea se acredita por diferencia, al céntimo.
      const cierra = cantidad > 0 && cantidad === disponible;
      const { valorVenta, igv } = cierra
        ? { valorVenta: redondear(l.valorVenta - l.valorAcreditado), igv: redondear(l.igv - l.igvAcreditado) }
        : montosLinea(l.afectacion, cantidad, l.valorUnitario, l.precioUnitario);
      return { linea: l, disponible, queda, cantidad, importe: redondear(valorVenta + igv), valorVenta, igv };
    });

    const partes = ajuste
      ? []
      : descuentoGlobal
      ? [{ afectacion: afectacionGlobal, ...partirImporte(numero(importeGlobal) || 0, afectacionGlobal) }]
      : filas.map((f) => ({ afectacion: f.linea.afectacion, valorVenta: f.valorVenta, igv: f.igv }));
    const suma = (a: Afectacion) =>
      redondear(partes.filter((p) => p.afectacion === a).reduce((s, p) => s + p.valorVenta, 0));
    const gravado = suma("Gravado");
    const exonerado = suma("Exonerado");
    const inafecto = suma("Inafecto");
    const igv = redondear(partes.reduce((s, p) => s + p.igv, 0));
    return { filas, gravado, exonerado, inafecto, igv, total: redondear(gravado + exonerado + inafecto + igv) };
  }, [c.lineas, cantidades, importes, importeGlobal, porItem, descuentoItem, descuentoGlobal, afectacionGlobal, ajuste]);

  const validar = (): string | undefined => {
    if (ajuste) {
      const problema = cuotas.problema(c.moneda);
      if (problema) return problema;
    }
    if (MOTIVOS_NOTA[motivo].total && tieneNotas)
      return "Este comprobante ya tiene notas: solo cabe devolver por ítem lo que falta o descontar.";
    if (porItem) {
      const elegidas = calculo.filas.filter((f) => f.cantidad !== 0);
      if (elegidas.length === 0) return "Indica cuántas unidades se devuelven de al menos un ítem.";
      const mala = elegidas.find((f) => !(f.cantidad > 0) || f.cantidad > f.disponible);
      if (mala)
        return mala.cantidad > 0
          ? `De ${mala.linea.descripcion} quedan ${mala.disponible} por devolver.`
          : "Las cantidades deben ser mayores que cero.";
      const excedida = elegidas.find((f) => f.importe > f.queda);
      if (excedida)
        return `${excedida.linea.descripcion} tuvo un descuento: devolver esa cantidad supera lo que queda de la línea (${formatoMonto(excedida.queda, c.moneda)}). Devuelve todo lo que falta.`;
    }
    if (descuentoItem) {
      const elegidas = calculo.filas.filter((f) => (importes[f.linea.orden] ?? "").trim() !== "");
      if (elegidas.length === 0) return "Escribe el descuento de al menos un ítem.";
      const mala = elegidas.find((f) => !importeValido(f.importe));
      if (mala) return `El descuento de ${mala.linea.descripcion} debe ser mayor que cero, con dos decimales como máximo.`;
      const excedida = elegidas.find((f) => f.importe >= f.queda);
      if (excedida)
        return `El descuento de ${excedida.linea.descripcion} debe ser menor que lo que queda de la línea (${formatoMonto(excedida.queda, c.moneda)}). Para acreditarla entera, devuélvela.`;
    }
    if (descuentoGlobal) {
      const importe = numero(importeGlobal);
      if (afectacionesMezcladas)
        return `${c.numero} mezcla líneas gravadas, exoneradas o inafectas: descuenta cada línea con un descuento por ítem.`;
      if (!importeValido(importe)) return "Escribe el descuento: un importe mayor que cero, con dos decimales como máximo.";
      if (importe >= saldo)
        return `El descuento debe ser menor que lo que queda de ${c.numero} (${formatoMonto(saldo, c.moneda)}). Para acreditarlo todo, anula la operación.`;
    }
    if (calculo.total > saldo)
      return `La nota acredita ${formatoMonto(calculo.total, c.moneda)} y de ${c.numero} solo quedan ${formatoMonto(saldo, c.moneda)} por acreditar.`;
    if (!sustento.trim()) return "Explica el motivo: va impreso en la nota y en el XML para SUNAT.";
  };

  const emitir = (e: React.FormEvent) => {
    e.preventDefault();
    const problema = validar();
    setError(problema);
    if (problema) return;

    iniciar(async () => {
      const r = await emitirNotaCredito({
        comprobanteId: c.id,
        motivo,
        sustento: sustento.trim(),
        items: calculo.filas.filter((f) => f.cantidad > 0).map((f) => ({ orden: f.linea.orden, cantidad: f.cantidad })),
        importe: descuentoGlobal ? numero(importeGlobal) : undefined,
        descuentos: calculo.filas
          .filter((f) => descuentoItem && f.importe > 0)
          .map((f) => ({ orden: f.linea.orden, importe: f.importe })),
        cuotas: ajuste ? cuotas.paraEnviar() : undefined,
        enviarAhora: enviarAhora && !porResumen,
      });
      if (r?.error) setError(r.error);
    });
  };

  const titulo = descuentoGlobal
    ? "Cuánto se descuenta"
    : descuentoItem
      ? "Qué ítems se rebajan"
      : porItem
        ? "Qué se devuelve"
        : "Se acredita todo el comprobante";
  const importeEscrito = numero(importeGlobal);

  return (
    <form onSubmit={emitir} className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_320px]">
      <div className="space-y-6">
        <fieldset className="tarjeta p-5">
          <legend className="sr-only">Motivo de la nota</legend>
          <p className="etiqueta">Motivo</p>
          <p className="ayuda -mt-0.5 mb-3">El código es el del catálogo 09 de SUNAT.</p>
          <div className="grid gap-3 sm:grid-cols-2">
            {motivos.map((m) => {
              const datos = MOTIVOS_NOTA[m];
              const bloqueado = datos.total && tieneNotas;
              return (
                <label
                  key={m}
                  className={`rounded-[4px] border p-4 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                    bloqueado
                      ? "cursor-not-allowed border-renglon-suave bg-papel/50 text-texto-suave"
                      : motivo === m
                        ? "cursor-pointer border-tinta bg-tinta/5 shadow-[inset_3px_0_0_var(--color-sello)]"
                        : "cursor-pointer border-renglon hover:border-tinta/50"
                  }`}
                >
                  <input
                    type="radio"
                    name="motivo"
                    value={m}
                    checked={motivo === m}
                    disabled={bloqueado}
                    onChange={() => {
                      setMotivo(m);
                      setError(undefined);
                    }}
                    className="sr-only"
                  />
                  <span className="flex items-baseline gap-2">
                    <span className="numero text-sm font-bold text-sello">{datos.codigo}</span>
                    <span className={`font-semibold ${bloqueado ? "" : "text-texto"}`}>{datos.nombre}</span>
                  </span>
                  <span className="mt-1 block text-sm text-texto-suave">
                    {bloqueado ? "No disponible: ya hay notas sobre este comprobante." : datos.ayuda}
                  </span>
                </label>
              );
            })}
          </div>
          {c.tipo === "Boleta" && (
            <p className="ayuda mt-3">
              Una boleta no admite descuentos por nota de crédito: SUNAT los observa. Devuelve los ítems o anula la
              operación.
            </p>
          )}
        </fieldset>

        {ajuste ? (
          <section className="tarjeta">
            <div className="px-5 py-3">
              <h2 className="font-bold text-texto">Nuevo cronograma de pago</h2>
              <p className="text-sm text-texto-suave">
                Reemplaza las cuotas sin cobrar de {c.numero}. Las cuotas suman lo que falta cobrar:{" "}
                <span className="monto font-semibold text-texto">{formatoMonto(c.porCobrar, c.moneda)}</span>
                {pendientes.length > 0 && (
                  <>
                    , hoy en {pendientes.length} {pendientes.length === 1 ? "cuota" : "cuotas"}, la última al{" "}
                    <span className="monto">{formatoFecha(pendientes[pendientes.length - 1].vencimiento)}</span>
                  </>
                )}
                .
              </p>
            </div>
            <EditorCuotas
              cuotas={cuotas}
              moneda={c.moneda}
              queEs=", lo que falta cobrar"
              alRepartir={() => setError(undefined)}
            />
          </section>
        ) : descuentoGlobal ? (
          <section className="tarjeta p-5">
            <h2 className="font-bold text-texto">
              <label htmlFor={`${idBase}-global`}>{titulo}</label>
            </h2>
            <p className="ayuda mb-4">El importe es con IGV: lo que el cliente deja de pagar.</p>
            <div className="flex flex-wrap items-end gap-x-6 gap-y-3">
              <div className="relative w-52">
                <span className="monto pointer-events-none absolute top-1/2 left-3 -translate-y-1/2 text-texto-suave">
                  {MONEDAS[c.moneda].simbolo}
                </span>
                <input
                  id={`${idBase}-global`}
                  className="campo monto py-2.5 pl-9 text-right text-xl font-bold"
                  inputMode="decimal"
                  placeholder="0.00"
                  value={importeGlobal}
                  onChange={(e) => setImporteGlobal(e.target.value)}
                />
              </div>
              <p className="pb-2 text-sm text-texto-suave">
                Quedan <span className="monto font-semibold text-texto">{formatoMonto(saldo, c.moneda)}</span> por acreditar
                {saldo !== c.total && <> de {formatoMonto(c.total, c.moneda)}</>}
                {importeValido(importeEscrito) && importeEscrito < saldo && (
                  <>; el descuento es el {((importeEscrito / saldo) * 100).toFixed(1)} % de eso</>
                )}
                .
              </p>
            </div>
            <p className="mt-4 border-t border-renglon-suave pt-3 text-sm text-texto-suave">
              La nota lleva una sola línea, «Descuento global sobre {c.numero}». No cambia lo vendido: después aún se
              puede devolver mercadería, sin pasar de lo que quede.
            </p>
          </section>
        ) : (
          <section className="tarjeta">
            <h2 className="border-b border-renglon px-5 py-3 font-bold text-texto">{titulo}</h2>
            <div className="overflow-x-auto">
              <table className="libro [&_td]:px-3 [&_th]:px-3">
                <thead>
                  <tr>
                    <th>Descripción</th>
                    {descuentoItem ? (
                      <>
                        <th className="text-right">Cobrado</th>
                        {tieneNotas && <th className="text-right">Queda</th>}
                        <th className="w-36 text-right">Descuento ({MONEDAS[c.moneda].simbolo})</th>
                      </>
                    ) : (
                      <>
                        <th className="text-right">Vendido</th>
                        {tieneNotas && <th className="text-right">Ya devuelto</th>}
                        <th className="w-32 text-right">{porItem ? "Devolver" : "Se acredita"}</th>
                      </>
                    )}
                    <th className="w-28 text-right">Importe</th>
                  </tr>
                </thead>
                <tbody>
                  {calculo.filas.map((f) => {
                    const l = f.linea;
                    const agotada = descuentoItem ? f.queda <= 0 : f.disponible <= 0;
                    return (
                      <tr key={l.orden} className={agotada ? "text-texto-suave" : undefined}>
                        <td className="min-w-44">
                          {l.descripcion}
                          <span className="block text-[13px] text-texto-suave">
                            {l.codigo},{" "}
                            {l.gratuita ? "de regalo" : `${formatoMonto(l.precioUnitario, c.moneda)} c/u`}
                          </span>
                        </td>
                        {descuentoItem ? (
                          <>
                            <td className="monto text-right whitespace-nowrap">
                              {formatoMonto(redondear(l.valorVenta + l.igv), c.moneda)}
                              <span className="block text-[13px] text-texto-suave">
                                {l.cantidad} {UNIDADES[l.unidadMedida] ?? l.unidadMedida}
                              </span>
                            </td>
                            {tieneNotas && (
                              <td className="monto text-right whitespace-nowrap text-numeradora">{formatoMonto(f.queda, c.moneda)}</td>
                            )}
                            <td className="text-right">
                              {agotada ? (
                                <span className="text-sm">Acreditado</span>
                              ) : (
                                <input
                                  aria-label={`Descuento para ${l.descripcion}, en ${MONEDAS[c.moneda].nombre.toLowerCase()} con IGV`}
                                  className="campo monto text-right"
                                  inputMode="decimal"
                                  placeholder="0.00"
                                  value={importes[l.orden] ?? ""}
                                  onChange={(e) => setImportes((is) => ({ ...is, [l.orden]: e.target.value }))}
                                />
                              )}
                            </td>
                          </>
                        ) : (
                          <>
                            <td className="monto text-right whitespace-nowrap">
                              {l.cantidad}{" "}
                              <span className="text-[13px] text-texto-suave">{UNIDADES[l.unidadMedida] ?? l.unidadMedida}</span>
                            </td>
                            {tieneNotas && (
                              <td className="monto text-right whitespace-nowrap text-numeradora">{l.acreditado || "—"}</td>
                            )}
                            <td className="text-right">
                              {!porItem ? (
                                <span className="monto">{l.cantidad}</span>
                              ) : agotada ? (
                                <span className="text-sm">Devuelto</span>
                              ) : (
                                <>
                                  <input
                                    id={`${idBase}-l${l.orden}`}
                                    aria-label={`Cantidad a devolver de ${l.descripcion}`}
                                    className="campo monto text-right"
                                    inputMode="decimal"
                                    placeholder="0"
                                    value={cantidades[l.orden] ?? ""}
                                    onChange={(e) => setCantidades((cs) => ({ ...cs, [l.orden]: e.target.value }))}
                                  />
                                  <button
                                    type="button"
                                    className="enlace mt-1 text-[13px]"
                                    onClick={() => setCantidades((cs) => ({ ...cs, [l.orden]: String(f.disponible) }))}
                                  >
                                    Todo ({f.disponible})
                                  </button>
                                </>
                              )}
                            </td>
                          </>
                        )}
                        <td className="monto text-right whitespace-nowrap font-semibold">
                          {f.importe > 0 ? formatoMonto(f.importe, c.moneda) : "—"}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            {descuentoItem && (
              <p className="border-t border-renglon-suave px-5 py-3 text-sm text-texto-suave">
                Escribe el descuento con IGV, por toda la línea. Cada ítem rebajado va en la nota como «Descuento:» y su
                descripción; no se devuelven unidades.
              </p>
            )}
          </section>
        )}

        <section className="tarjeta p-5">
          <div className="flex items-baseline justify-between">
            <label htmlFor={`${idBase}-sustento`} className="etiqueta">
              Sustento
            </label>
            <span className={`monto text-[13px] ${sustento.length > LARGO_SUSTENTO ? "text-rechazado" : "text-texto-suave"}`}>
              {sustento.length}/{LARGO_SUSTENTO}
            </span>
          </div>
          <textarea
            id={`${idBase}-sustento`}
            className="campo min-h-24"
            maxLength={LARGO_SUSTENTO}
            placeholder={PLACEHOLDER_SUSTENTO[ajuste ? "ajuste" : esDescuento ? "descuento" : "devolucion"]}
            value={sustento}
            onChange={(e) => setSustento(e.target.value)}
          />
          <p className="ayuda">Va impreso en la nota y en el XML que recibe SUNAT.</p>
        </section>
      </div>

      <aside className="xl:sticky xl:top-8 xl:self-start">
        <div className="tarjeta space-y-4 p-5">
          <div>
            <h2 className="font-bold text-texto">Resumen</h2>
            <p className="text-sm text-texto-suave">
              Le toca el número{" "}
              <span className="numero font-bold text-numeradora">
                {serie.codigo}-{serie.ultimoCorrelativo + 1}
              </span>
            </p>
          </div>
          {ajuste && (
            <p className="text-sm text-texto-suave">
              No acredita importes: la nota va en cero y solo cambia las cuotas de lo que falta cobrar.
            </p>
          )}
          <dl className={`monto space-y-1.5 text-sm ${ajuste ? "hidden" : ""}`}>
            <div className="flex justify-between text-texto-suave">
              <dt>Op. gravada</dt>
              <dd>{formatoMonto(calculo.gravado, c.moneda)}</dd>
            </div>
            {calculo.exonerado > 0 && (
              <div className="flex justify-between text-texto-suave">
                <dt>Op. exonerada</dt>
                <dd>{formatoMonto(calculo.exonerado, c.moneda)}</dd>
              </div>
            )}
            {calculo.inafecto > 0 && (
              <div className="flex justify-between text-texto-suave">
                <dt>Op. inafecta</dt>
                <dd>{formatoMonto(calculo.inafecto, c.moneda)}</dd>
              </div>
            )}
            <div className="flex justify-between text-texto-suave">
              <dt>IGV (18%)</dt>
              <dd>{formatoMonto(calculo.igv, c.moneda)}</dd>
            </div>
            <div className="flex justify-between border-t-[3px] border-double border-renglon pt-2 text-xl font-bold text-texto">
              <dt>Crédito</dt>
              <dd className="total-final text-numeradora">{formatoCredito(calculo.total, c.moneda)}</dd>
            </div>
          </dl>
          {tieneNotas && (
            <p className="text-[13px] text-texto-suave">
              De {c.numero} quedan <span className="monto">{formatoMonto(saldo, c.moneda)}</span> por acreditar.
            </p>
          )}

          {porResumen ? (
            <p className="text-sm text-texto-suave">
              Va a SUNAT en el resumen diario de hoy, junto con las boletas. Se envía desde{" "}
              <Link href="/resumenes" className="enlace">
                Resumen diario
              </Link>{" "}
              o, mañana, automáticamente.
            </p>
          ) : (
            <label className="flex items-start gap-2 text-sm text-texto">
              <input
                type="checkbox"
                className="mt-0.5 accent-tinta"
                checked={enviarAhora}
                onChange={(e) => setEnviarAhora(e.target.checked)}
              />
              <span>
                Enviar a SUNAT al emitir
                <span className="block text-[13px] text-texto-suave">Si no, se envía automáticamente en unos segundos.</span>
              </span>
            </label>
          )}

          {error && <Aviso>{error}</Aviso>}

          <button type="submit" className="boton w-full py-2.5" disabled={emitiendo}>
            {emitiendo ? "Emitiendo…" : "Emitir nota de crédito"}
          </button>
          <p className="text-[13px] text-texto-suave">
            Al emitir se firma la nota y se consume el número. Una nota emitida no se edita ni se borra.
          </p>
        </div>
      </aside>
    </form>
  );
}
