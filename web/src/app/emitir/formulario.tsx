"use client";

import Link from "next/link";
import { useId, useMemo, useState, useTransition } from "react";
import { emitirComprobante } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { Cliente, Producto, Serie } from "@/lib/api";
import { formatoSoles, redondear, TASA_IGV, TIPOS_DOCUMENTO, UNIDADES } from "@/lib/formato";

/** Desde este total una boleta debe identificar al comprador (igual que el backend). */
const LIMITE_BOLETA_SIN_DOCUMENTO = 700;

interface Linea {
  clave: number;
  productoId: number | "";
  cantidad: string;
}

export function FormularioEmision({
  series,
  clientes,
  productos,
}: {
  series: Serie[];
  clientes: Cliente[];
  productos: Producto[];
}) {
  const idBase = useId();
  const [serie, setSerie] = useState(series[0]?.codigo ?? "");
  const [clienteId, setClienteId] = useState<number | "">("");
  const [lineas, setLineas] = useState<Linea[]>([{ clave: 0, productoId: "", cantidad: "1" }]);
  const [enviarAhora, setEnviarAhora] = useState(true);
  const [error, setError] = useState<string>();
  const [emitiendo, iniciar] = useTransition();

  const serieActual = series.find((s) => s.codigo === serie);
  const esFactura = serieActual?.tipo === "Factura";
  const clientesPermitidos = esFactura ? clientes.filter((c) => c.tipoDocumento === "Ruc") : clientes;
  const cliente = clientes.find((c) => c.id === clienteId);

  const calculo = useMemo(() => {
    const filas = lineas.map((l) => {
      const producto = productos.find((p) => p.id === l.productoId);
      const cantidad = Number(l.cantidad.replace(",", "."));
      if (!producto || !(cantidad > 0)) return { producto, cantidad, valorVenta: 0, igv: 0 };
      const valorVenta = redondear(cantidad * producto.valorUnitario);
      return { producto, cantidad, valorVenta, igv: redondear(valorVenta * TASA_IGV) };
    });
    const gravado = redondear(filas.reduce((s, f) => s + f.valorVenta, 0));
    const igv = redondear(filas.reduce((s, f) => s + f.igv, 0));
    return { filas, gravado, igv, total: redondear(gravado + igv) };
  }, [lineas, productos]);

  const boletaSinDocumentoExcedida =
    !esFactura && cliente?.tipoDocumento === "SinDocumento" && calculo.total > LIMITE_BOLETA_SIN_DOCUMENTO;

  const cambiarSerie = (codigo: string) => {
    setSerie(codigo);
    const nueva = series.find((s) => s.codigo === codigo);
    if (nueva?.tipo === "Factura" && cliente && cliente.tipoDocumento !== "Ruc") setClienteId("");
  };

  const actualizar = (clave: number, cambios: Partial<Linea>) =>
    setLineas((ls) => ls.map((l) => (l.clave === clave ? { ...l, ...cambios } : l)));

  const validar = (): string | undefined => {
    if (!serieActual) return "Elige una serie.";
    if (!cliente) return esFactura ? "Elige un cliente con RUC." : "Elige un cliente.";
    if (calculo.filas.some((f) => !f.producto)) return "Cada línea debe tener un producto.";
    if (calculo.filas.some((f) => !(f.cantidad > 0))) return "Las cantidades deben ser mayores que cero.";
    if (boletaSinDocumentoExcedida)
      return `Una boleta mayor a S/ ${LIMITE_BOLETA_SIN_DOCUMENTO} debe identificar al comprador con DNI o RUC.`;
  };

  const emitir = (e: React.FormEvent) => {
    e.preventDefault();
    const problema = validar();
    setError(problema);
    if (problema) return;

    iniciar(async () => {
      const r = await emitirComprobante({
        serie,
        clienteId: Number(clienteId),
        items: calculo.filas.map((f) => ({ productoId: f.producto!.id, cantidad: f.cantidad })),
        enviarAhora,
      });
      if (r?.error) setError(r.error);
    });
  };

  return (
    <form onSubmit={emitir} className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_320px]">
      <div className="space-y-6">
        <fieldset className="tarjeta p-5">
          <legend className="sr-only">Tipo de comprobante</legend>
          <p className="etiqueta">Tipo de comprobante</p>
          <div className="grid gap-3 sm:grid-cols-2">
            {series.map((s) => (
              <label
                key={s.codigo}
                className={`cursor-pointer rounded-lg border p-4 transition ${
                  serie === s.codigo
                    ? "border-marca-500 bg-marca-50 ring-1 ring-marca-500"
                    : "border-slate-200 hover:border-slate-300"
                }`}
              >
                <input
                  type="radio"
                  name="serie"
                  value={s.codigo}
                  checked={serie === s.codigo}
                  onChange={() => cambiarSerie(s.codigo)}
                  className="sr-only"
                />
                <span className="block font-medium text-slate-900">{s.tipo === "Factura" ? "Factura" : "Boleta de venta"}</span>
                <span className="monto mt-0.5 block text-sm text-slate-500">
                  Serie {s.codigo} · siguiente N.º {s.ultimoCorrelativo + 1}
                </span>
              </label>
            ))}
          </div>
        </fieldset>

        <section className="tarjeta p-5">
          <div className="mb-1 flex items-baseline justify-between">
            <label htmlFor={`${idBase}-cliente`} className="etiqueta">
              Cliente {esFactura && <span className="font-normal text-slate-400">(solo con RUC)</span>}
            </label>
            <Link href="/clientes" className="text-xs font-medium text-marca-600 hover:underline">
              Registrar cliente
            </Link>
          </div>
          <select
            id={`${idBase}-cliente`}
            className="campo"
            value={clienteId}
            onChange={(e) => setClienteId(e.target.value ? Number(e.target.value) : "")}
          >
            <option value="">Elige un cliente…</option>
            {clientesPermitidos.map((c) => (
              <option key={c.id} value={c.id}>
                {c.razonSocial}
                {c.tipoDocumento !== "SinDocumento" && ` — ${TIPOS_DOCUMENTO[c.tipoDocumento]} ${c.numeroDocumento}`}
              </option>
            ))}
          </select>
          {cliente?.direccion && <p className="mt-2 text-xs text-slate-500">{cliente.direccion}</p>}
        </section>

        <section className="tarjeta overflow-hidden">
          <div className="flex items-center justify-between border-b border-slate-200 px-5 py-3">
            <h2 className="text-sm font-medium text-slate-700">Productos</h2>
            <Link href="/productos" className="text-xs font-medium text-marca-600 hover:underline">
              Registrar producto
            </Link>
          </div>
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-left text-xs font-medium text-slate-500">
              <tr>
                <th className="px-5 py-2">Producto</th>
                <th className="w-28 px-2 py-2">Cantidad</th>
                <th className="w-32 px-2 py-2 text-right">P. unit.</th>
                <th className="w-32 px-2 py-2 text-right">Importe</th>
                <th className="w-12 px-2 py-2">
                  <span className="sr-only">Quitar</span>
                </th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {lineas.map((l, i) => {
                const fila = calculo.filas[i];
                return (
                  <tr key={l.clave}>
                    <td className="px-5 py-2">
                      <select
                        aria-label={`Producto de la línea ${i + 1}`}
                        className="campo"
                        value={l.productoId}
                        onChange={(e) => actualizar(l.clave, { productoId: e.target.value ? Number(e.target.value) : "" })}
                      >
                        <option value="">Elige un producto…</option>
                        {productos.map((p) => (
                          <option key={p.id} value={p.id}>
                            {p.descripcion} ({p.codigo})
                          </option>
                        ))}
                      </select>
                    </td>
                    <td className="px-2 py-2">
                      <div className="flex items-center gap-1.5">
                        <input
                          aria-label={`Cantidad de la línea ${i + 1}`}
                          className="campo monto text-right"
                          inputMode="decimal"
                          value={l.cantidad}
                          onChange={(e) => actualizar(l.clave, { cantidad: e.target.value })}
                        />
                      </div>
                      {fila.producto && (
                        <span className="mt-0.5 block text-right text-xs text-slate-400">
                          {UNIDADES[fila.producto.unidadMedida] ?? fila.producto.unidadMedida}
                        </span>
                      )}
                    </td>
                    <td className="monto px-2 py-2 text-right whitespace-nowrap text-slate-600">
                      {fila.producto ? formatoSoles(fila.producto.precioUnitario) : "—"}
                    </td>
                    <td className="monto px-2 py-2 text-right whitespace-nowrap font-medium">
                      {fila.valorVenta ? formatoSoles(fila.valorVenta + fila.igv) : "—"}
                    </td>
                    <td className="px-2 py-2 text-center">
                      <button
                        type="button"
                        onClick={() => setLineas((ls) => ls.filter((x) => x.clave !== l.clave))}
                        disabled={lineas.length === 1}
                        aria-label={`Quitar la línea ${i + 1}`}
                        className="rounded p-1 text-slate-400 hover:bg-slate-100 hover:text-red-600 disabled:invisible"
                      >
                        ✕
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <div className="border-t border-slate-100 px-5 py-3">
            <button
              type="button"
              className="text-sm font-medium text-marca-600 hover:underline"
              onClick={() =>
                setLineas((ls) => [...ls, { clave: Math.max(...ls.map((x) => x.clave)) + 1, productoId: "", cantidad: "1" }])
              }
            >
              + Agregar producto
            </button>
          </div>
        </section>
      </div>

      <aside className="xl:sticky xl:top-8 xl:self-start">
        <div className="tarjeta space-y-4 p-5">
          <h2 className="text-sm font-medium text-slate-700">Resumen</h2>
          <dl className="monto space-y-1.5 text-sm">
            <div className="flex justify-between text-slate-600">
              <dt>Op. gravada</dt>
              <dd>{formatoSoles(calculo.gravado)}</dd>
            </div>
            <div className="flex justify-between text-slate-600">
              <dt>IGV (18%)</dt>
              <dd>{formatoSoles(calculo.igv)}</dd>
            </div>
            <div className="flex justify-between border-t border-slate-200 pt-2 text-lg font-semibold text-slate-900">
              <dt>Total</dt>
              <dd>{formatoSoles(calculo.total)}</dd>
            </div>
          </dl>

          {boletaSinDocumentoExcedida && (
            <Aviso>
              Una boleta mayor a S/ {LIMITE_BOLETA_SIN_DOCUMENTO} debe identificar al comprador con DNI o RUC.
            </Aviso>
          )}

          <label className="flex items-start gap-2 text-sm text-slate-700">
            <input
              type="checkbox"
              className="mt-0.5 accent-marca-700"
              checked={enviarAhora}
              onChange={(e) => setEnviarAhora(e.target.checked)}
            />
            <span>
              Enviar a SUNAT al emitir
              <span className="block text-xs text-slate-500">Si no, se envía automáticamente en unos segundos.</span>
            </span>
          </label>

          {error && <Aviso>{error}</Aviso>}

          <button type="submit" className="boton w-full py-2.5" disabled={emitiendo}>
            {emitiendo ? "Emitiendo…" : `Emitir ${esFactura ? "factura" : "boleta"}`}
          </button>
          <p className="text-xs text-slate-500">
            Al emitir se firma el comprobante y se consume el número. Un comprobante emitido no se puede editar.
          </p>
        </div>
      </aside>
    </form>
  );
}
