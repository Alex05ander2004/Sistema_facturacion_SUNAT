"use client";

import { useId, useMemo, useState, useTransition } from "react";
import { emitirNotaCredito } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { ComprobanteDetalle, MotivoNota, Serie } from "@/lib/api";
import { formatoCredito, formatoSoles, MOTIVOS_NOTA, redondear, TASA_IGV, UNIDADES } from "@/lib/formato";

/** Igual que el backend (Comprobante.LargoMaximoSustento). */
const LARGO_SUSTENTO = 250;

const numero = (texto: string) => Number(texto.replace(",", "."));

export function FormularioNota({ comprobante: c, serie }: { comprobante: ComprobanteDetalle; serie: Serie }) {
  const idBase = useId();
  // Solo las notas de crédito restan; una de débito no cambia lo vendido.
  const tieneNotas = c.notas.some((n) => n.tipo === "NotaCredito" && n.estado !== "Rechazado");
  const motivos = (Object.keys(MOTIVOS_NOTA) as MotivoNota[]).filter(
    (m) => m !== "AnulacionErrorRuc" || c.tipo === "Factura",
  );

  const [motivo, setMotivo] = useState<MotivoNota>(tieneNotas ? "DevolucionPorItem" : "AnulacionOperacion");
  // Cantidad a devolver por línea, como texto mientras se escribe. Vacío: no se devuelve.
  const [cantidades, setCantidades] = useState<Record<number, string>>({});
  const [sustento, setSustento] = useState("");
  const [enviarAhora, setEnviarAhora] = useState(true);
  const [error, setError] = useState<string>();
  const [emitiendo, iniciar] = useTransition();

  const porItem = motivo === "DevolucionPorItem";

  const calculo = useMemo(() => {
    const filas = c.lineas.map((l) => {
      const disponible = redondear((l.cantidad - l.acreditado) * 10000) / 10000;
      const cantidad = porItem ? numero(cantidades[l.orden] ?? "") || 0 : l.cantidad;
      // Igual que el backend: lo último que queda de una línea se acredita por diferencia, al céntimo.
      const cierra = cantidad > 0 && cantidad === disponible;
      const valorVenta = cierra ? redondear(l.valorVenta - l.valorAcreditado) : redondear(cantidad * l.valorUnitario);
      const igv = cierra ? redondear(l.igv - l.igvAcreditado) : redondear(valorVenta * TASA_IGV);
      return { linea: l, disponible, cantidad, valorVenta, igv };
    });
    const gravado = redondear(filas.reduce((s, f) => s + f.valorVenta, 0));
    const igv = redondear(filas.reduce((s, f) => s + f.igv, 0));
    return { filas, gravado, igv, total: redondear(gravado + igv) };
  }, [c.lineas, cantidades, porItem]);

  const validar = (): string | undefined => {
    if (MOTIVOS_NOTA[motivo].total && tieneNotas)
      return "Este comprobante ya tiene notas: solo cabe devolver por ítem lo que falta.";
    if (porItem) {
      const elegidas = calculo.filas.filter((f) => f.cantidad !== 0);
      if (elegidas.length === 0) return "Indica cuántas unidades se devuelven de al menos un ítem.";
      const mala = elegidas.find((f) => !(f.cantidad > 0) || f.cantidad > f.disponible);
      if (mala)
        return mala.cantidad > 0
          ? `De ${mala.linea.descripcion} quedan ${mala.disponible} por devolver.`
          : "Las cantidades deben ser mayores que cero.";
    }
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
        enviarAhora,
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
                    onChange={() => setMotivo(m)}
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
        </fieldset>

        <section className="tarjeta overflow-x-auto">
          <h2 className="border-b border-renglon px-5 py-3 font-bold text-texto">
            {porItem ? "Qué se devuelve" : "Se acredita todo el comprobante"}
          </h2>
          <table className="libro [&_td]:px-3 [&_th]:px-3">
            <thead>
              <tr>
                <th>Descripción</th>
                <th className="text-right">Vendido</th>
                {tieneNotas && <th className="text-right">Ya devuelto</th>}
                <th className="w-32 text-right">{porItem ? "Devolver" : "Se acredita"}</th>
                <th className="w-28 text-right">Importe</th>
              </tr>
            </thead>
            <tbody>
              {calculo.filas.map((f) => {
                const l = f.linea;
                const agotada = f.disponible <= 0;
                return (
                  <tr key={l.orden} className={agotada ? "text-texto-suave" : undefined}>
                    <td className="min-w-44">
                      {l.descripcion}
                      <span className="block text-[13px] text-texto-suave">
                        {l.codigo}, {formatoSoles(l.precioUnitario)} c/u
                      </span>
                    </td>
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
                    <td className="monto text-right whitespace-nowrap font-semibold">
                      {f.valorVenta > 0 ? formatoSoles(f.valorVenta + f.igv) : "—"}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </section>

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
            placeholder="Por ejemplo: el cliente devolvió un café por llegar frío."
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
              <dd>{formatoSoles(calculo.gravado)}</dd>
            </div>
            <div className="flex justify-between text-texto-suave">
              <dt>IGV (18%)</dt>
              <dd>{formatoSoles(calculo.igv)}</dd>
            </div>
            <div className="flex justify-between border-t-[3px] border-double border-renglon pt-2 text-xl font-bold text-texto">
              <dt>Crédito</dt>
              <dd className="total-final text-numeradora">{formatoCredito(calculo.total)}</dd>
            </div>
          </dl>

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
