"use client";

import Link from "next/link";
import { useId, useMemo, useState, useTransition } from "react";
import { emitirNotaDebito } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { Afectacion, MotivoDebito, Serie } from "@/lib/api";
import { formatoMonto, montosLinea, MOTIVOS_DEBITO, redondear, TASA_IGV } from "@/lib/formato";

/** Igual que el backend (Comprobante.LargoMaximoSustento y ComprobanteLinea.LargoMaximoDescripcion). */
const LARGO_SUSTENTO = 250;
const LARGO_DESCRIPCION = 250;

interface Concepto {
  clave: number;
  descripcion: string;
  cantidad: string;
  valorUnitario: string;
  /** Vacío: aún no se decidió si lleva IGV. */
  afectacion: Afectacion | "";
}

const numero = (texto: string) => Number(texto.replace(",", "."));

export function FormularioNotaDebito({
  comprobanteId,
  serie,
  moneda,
  porResumen,
}: {
  comprobanteId: number;
  serie: Serie;
  moneda: string;
  /** La nota va en el resumen diario: no se envía al emitir. */
  porResumen: boolean;
}) {
  const idBase = useId();
  const [motivo, setMotivo] = useState<MotivoDebito>("InteresesMora");
  const sugerida = (m: MotivoDebito): Afectacion | "" => MOTIVOS_DEBITO[m].afectacion ?? "";
  const nuevo = (clave: number, m: MotivoDebito): Concepto => ({
    clave,
    descripcion: "",
    cantidad: "1",
    valorUnitario: "",
    afectacion: sugerida(m),
  });
  const [conceptos, setConceptos] = useState<Concepto[]>([nuevo(0, "InteresesMora")]);
  const [sustento, setSustento] = useState("");
  const [enviarAhora, setEnviarAhora] = useState(true);
  const [error, setError] = useState<string>();
  const [emitiendo, iniciar] = useTransition();

  const calculo = useMemo(() => {
    const filas = conceptos.map((c) => {
      const cantidad = numero(c.cantidad);
      const valor = numero(c.valorUnitario);
      if (!(cantidad > 0 && valor > 0)) return { cantidad, valor, valorVenta: 0, igv: 0 };
      // El precio con IGV sale del valor, como en el backend.
      const precio = c.afectacion === "Gravado" ? redondear(valor * (1 + TASA_IGV)) : valor;
      // Sin afectación elegida todavía, se muestra sin IGV.
      return { cantidad, valor, ...montosLinea(c.afectacion || "Inafecto", cantidad, valor, precio) };
    });
    const suma = (af: Afectacion) =>
      redondear(filas.reduce((s, f, i) => s + (conceptos[i].afectacion === af ? f.valorVenta : 0), 0));
    const gravado = suma("Gravado");
    const exonerado = suma("Exonerado");
    const inafecto = suma("Inafecto");
    const igv = redondear(filas.reduce((s, f) => s + f.igv, 0));
    return { filas, gravado, exonerado, inafecto, igv, total: redondear(gravado + exonerado + inafecto + igv) };
  }, [conceptos]);

  const actualizar = (clave: number, cambios: Partial<Concepto>) =>
    setConceptos((cs) => cs.map((c) => (c.clave === clave ? { ...c, ...cambios } : c)));

  const cambiarMotivo = (m: MotivoDebito) => {
    setMotivo(m);
    // Los conceptos aún sin decidir toman la afectación sugerida del nuevo motivo.
    setConceptos((cs) => cs.map((c) => (c.afectacion === "" ? { ...c, afectacion: sugerida(m) } : c)));
  };

  const validar = (): string | undefined => {
    for (const [i, c] of conceptos.entries()) {
      const f = calculo.filas[i];
      if (!c.descripcion.trim()) return `Describe el concepto ${i + 1}.`;
      if (!(f.cantidad > 0)) return `La cantidad del concepto ${i + 1} debe ser mayor que cero.`;
      if (!(f.valor > 0)) return `Indica el importe del concepto ${i + 1}.`;
      if (!c.afectacion) return `Indica si el concepto ${i + 1} lleva IGV.`;
    }
    if (!sustento.trim()) return "Explica el motivo: va impreso en la nota y en el XML para SUNAT.";
  };

  const emitir = (e: React.FormEvent) => {
    e.preventDefault();
    const problema = validar();
    setError(problema);
    if (problema) return;

    iniciar(async () => {
      const r = await emitirNotaDebito({
        comprobanteId,
        motivo,
        sustento: sustento.trim(),
        conceptos: conceptos.map((c, i) => ({
          descripcion: c.descripcion.trim(),
          cantidad: calculo.filas[i].cantidad,
          valorUnitario: calculo.filas[i].valor,
          afectacion: c.afectacion as Afectacion,
        })),
        enviarAhora: enviarAhora && !porResumen,
      });
      if (r?.error) setError(r.error);
    });
  };

  return (
    <form onSubmit={emitir} className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_320px]">
      <div className="space-y-6">
        <fieldset className="tarjeta p-5">
          <legend className="sr-only">Motivo de la nota</legend>
          <p className="etiqueta">Motivo</p>
          <p className="ayuda -mt-0.5 mb-3">El código es el del catálogo 10 de SUNAT.</p>
          <div className="grid gap-3 2xl:grid-cols-3">
            {(Object.keys(MOTIVOS_DEBITO) as MotivoDebito[]).map((m) => {
              const datos = MOTIVOS_DEBITO[m];
              return (
                <label
                  key={m}
                  className={`cursor-pointer rounded-[4px] border p-4 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                    motivo === m
                      ? "border-tinta bg-tinta/5 shadow-[inset_3px_0_0_var(--color-sello)]"
                      : "border-renglon hover:border-tinta/50"
                  }`}
                >
                  <input
                    type="radio"
                    name="motivo"
                    value={m}
                    checked={motivo === m}
                    onChange={() => cambiarMotivo(m)}
                    className="sr-only"
                  />
                  <span className="flex items-baseline gap-2">
                    <span className="numero text-sm font-bold text-sello">{datos.codigo}</span>
                    <span className="font-semibold text-texto">{datos.nombre}</span>
                  </span>
                  <span className="mt-1 block text-sm text-texto-suave">{datos.ayuda}</span>
                </label>
              );
            })}
          </div>
        </fieldset>

        <section className="tarjeta">
          <div className="border-b border-renglon px-5 py-3">
            <h2 className="font-bold text-texto">Qué se cobra</h2>
            <p className="text-sm text-texto-suave">
              Si no sabes si un concepto lleva IGV (los intereses o las penalidades, por ejemplo), confírmalo con tu
              contador antes de emitir.
            </p>
          </div>
          {/* Cada concepto ocupa dos renglones: qué se cobra, y debajo cuánto y si lleva IGV. */}
          <ol>
            {conceptos.map((c, i) => {
              const f = calculo.filas[i];
              return (
                <li key={c.clave} className="space-y-3 border-b border-renglon-suave px-5 py-4 last:border-b-0">
                  <div className="flex items-start gap-3">
                    <span className="numero pt-2 text-sm text-texto-suave">{i + 1}</span>
                    <div className="min-w-0 flex-1">
                      <label htmlFor={`${idBase}-d${c.clave}`} className="sr-only">
                        Descripción del concepto {i + 1}
                      </label>
                      <input
                        id={`${idBase}-d${c.clave}`}
                        className="campo"
                        maxLength={LARGO_DESCRIPCION}
                        placeholder="Por ejemplo: intereses por 10 días de atraso"
                        value={c.descripcion}
                        onChange={(e) => actualizar(c.clave, { descripcion: e.target.value })}
                      />
                    </div>
                    <button
                      type="button"
                      onClick={() => setConceptos((cs) => cs.filter((x) => x.clave !== c.clave))}
                      disabled={conceptos.length === 1}
                      aria-label={`Quitar el concepto ${i + 1}`}
                      className="mt-1 rounded p-1 text-texto-suave hover:bg-papel hover:text-rechazado disabled:invisible"
                    >
                      ✕
                    </button>
                  </div>
                  <div className="flex flex-wrap items-end gap-x-4 gap-y-3 pl-6">
                    <div className="w-24">
                      <label htmlFor={`${idBase}-c${c.clave}`} className="ayuda mt-0 mb-1 block">
                        Cantidad
                      </label>
                      <input
                        id={`${idBase}-c${c.clave}`}
                        className="campo monto text-right"
                        inputMode="decimal"
                        value={c.cantidad}
                        onChange={(e) => actualizar(c.clave, { cantidad: e.target.value })}
                      />
                    </div>
                    <div className="w-36">
                      <label htmlFor={`${idBase}-v${c.clave}`} className="ayuda mt-0 mb-1 block">
                        Valor unit. sin IGV
                      </label>
                      <input
                        id={`${idBase}-v${c.clave}`}
                        className="campo monto text-right"
                        inputMode="decimal"
                        placeholder="0.00"
                        value={c.valorUnitario}
                        onChange={(e) => actualizar(c.clave, { valorUnitario: e.target.value })}
                      />
                    </div>
                    <fieldset>
                      <legend className="ayuda mt-0 mb-1">¿Lleva IGV?</legend>
                      <div
                        className={`inline-flex overflow-hidden rounded-[3px] border ${c.afectacion ? "border-renglon" : "border-pendiente"}`}
                      >
                        {(["Gravado", "Exonerado", "Inafecto"] as const).map((a) => (
                          <label
                            key={a}
                            className={`cursor-pointer px-3 py-2 text-sm font-semibold whitespace-nowrap transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                              c.afectacion === a ? "bg-tinta text-hoja" : "bg-hoja text-texto-suave hover:bg-papel"
                            }`}
                          >
                            <input
                              type="radio"
                              name={`${idBase}-af-${c.clave}`}
                              value={a}
                              checked={c.afectacion === a}
                              onChange={() => actualizar(c.clave, { afectacion: a })}
                              className="sr-only"
                            />
                            {a === "Gravado" ? "Sí, gravado" : a === "Exonerado" ? "No, exonerado" : "No, inafecto"}
                          </label>
                        ))}
                      </div>
                    </fieldset>
                    <p className="monto ml-auto pb-2 text-right font-semibold whitespace-nowrap text-texto">
                      {f.valorVenta ? formatoMonto(f.valorVenta + f.igv, moneda) : "—"}
                    </p>
                  </div>
                </li>
              );
            })}
          </ol>
          <div className="border-t border-renglon px-5 py-3">
            <button
              type="button"
              className="enlace text-sm"
              onClick={() => setConceptos((cs) => [...cs, nuevo(Math.max(...cs.map((x) => x.clave)) + 1, motivo)])}
            >
              Agregar otro concepto
            </button>
          </div>
        </section>

        <section className="tarjeta p-5">
          <div className="flex items-baseline justify-between">
            <label htmlFor={`${idBase}-sustento`} className="etiqueta">
              Sustento
            </label>
            <span className="monto text-[13px] text-texto-suave">
              {sustento.length}/{LARGO_SUSTENTO}
            </span>
          </div>
          <textarea
            id={`${idBase}-sustento`}
            className="campo min-h-24"
            maxLength={LARGO_SUSTENTO}
            placeholder="Por ejemplo: la factura venció el 30/11 y se pagó el 10/12."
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
          <dl className="monto space-y-1.5 text-sm">
            <div className="flex justify-between text-texto-suave">
              <dt>Op. gravada</dt>
              <dd>{formatoMonto(calculo.gravado, moneda)}</dd>
            </div>
            {calculo.exonerado > 0 && (
              <div className="flex justify-between text-texto-suave">
                <dt>Op. exonerada</dt>
                <dd>{formatoMonto(calculo.exonerado, moneda)}</dd>
              </div>
            )}
            {calculo.inafecto > 0 && (
              <div className="flex justify-between text-texto-suave">
                <dt>Op. inafecta</dt>
                <dd>{formatoMonto(calculo.inafecto, moneda)}</dd>
              </div>
            )}
            <div className="flex justify-between text-texto-suave">
              <dt>IGV (18%)</dt>
              <dd>{formatoMonto(calculo.igv, moneda)}</dd>
            </div>
            <div className="flex justify-between border-t-[3px] border-double border-renglon pt-2 text-xl font-bold text-texto">
              <dt>A cobrar</dt>
              <dd className="total-final">{formatoMonto(calculo.total, moneda)}</dd>
            </div>
          </dl>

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
            {emitiendo ? "Emitiendo…" : "Emitir nota de débito"}
          </button>
          <p className="text-[13px] text-texto-suave">
            Al emitir se firma la nota y se consume el número. Una nota emitida no se edita ni se borra.
          </p>
        </div>
      </aside>
    </form>
  );
}
