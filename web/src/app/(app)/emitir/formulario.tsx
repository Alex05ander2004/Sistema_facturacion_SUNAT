"use client";

import Link from "next/link";
import { useId, useMemo, useState, useTransition } from "react";
import { emitirComprobante } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type {
  Afectacion,
  Cliente,
  Producto,
  Serie,
  ServicioDetraccion,
} from "@/lib/api";
import {
  AFECTACIONES,
  formatoFecha,
  formatoMonto,
  hoyEnLima,
  MONEDAS,
  type Moneda,
  redondear,
  montosLinea,
  sumarDias,
  TIPOS_DOCUMENTO,
  UNIDADES,
} from "@/lib/formato";

/** Desde este total una boleta debe identificar al comprador (igual que el backend). */
const LIMITE_BOLETA_SIN_DOCUMENTO = 700;

/** Desde más de este total una factura en soles puede estar sujeta a detracción (igual que el backend). */
const MINIMO_DETRACCION = 700;

/** Como el backend: una venta al crédito lleva de 1 a 24 cuotas. */
const MAXIMO_CUOTAS = 24;

interface CuotaEditable {
  clave: number;
  vencimiento: string;
  monto: string;
}

/** Reparte un monto en n cuotas iguales al céntimo; la última absorbe la diferencia. */
function repartir(total: number, n: number) {
  const centimos = Math.round(total * 100);
  const base = Math.floor(centimos / n);
  return Array.from({ length: n }, (_, i) =>
    i === n - 1 ? (centimos - base * (n - 1)) / 100 : base / 100,
  );
}

const aNumero = (texto: string) => Number(texto.replace(",", "."));

interface Linea {
  clave: number;
  productoId: number | "";
  cantidad: string;
}

export function FormularioEmision({
  series,
  clientes,
  productos,
  boletasPorResumen,
  servicios,
  cuentaDetracciones,
}: {
  series: Serie[];
  clientes: Cliente[];
  productos: Producto[];
  /** La empresa informa las boletas en el resumen diario: no se envían al emitir. */
  boletasPorResumen: boolean;
  /** Servicios sujetos a detracción, con su porcentaje. */
  servicios: ServicioDetraccion[];
  cuentaDetracciones: string | null;
}) {
  const idBase = useId();
  const [serie, setSerie] = useState(series[0]?.codigo ?? "");
  const [clienteId, setClienteId] = useState<number | "">("");
  const [lineas, setLineas] = useState<Linea[]>([
    { clave: 0, productoId: "", cantidad: "1" },
  ]);
  // La moneda del comprobante es la de sus productos: solo se ofrecen los de la moneda elegida.
  const [moneda, setMoneda] = useState<Moneda>("PEN");
  const monedasConProductos = (Object.keys(MONEDAS) as Moneda[]).filter((m) =>
    productos.some((p) => p.moneda === m),
  );
  const productosDeLaMoneda = productos.filter((p) => p.moneda === moneda);
  const [enviarAhora, setEnviarAhora] = useState(true);
  const [codigoDetraccion, setCodigoDetraccion] = useState("");
  const hoy = useMemo(() => hoyEnLima(), []);
  const [alCredito, setAlCredito] = useState(false);
  const [cuotas, setCuotas] = useState<CuotaEditable[]>([
    { clave: 0, vencimiento: sumarDias(hoyEnLima(), 30), monto: "" },
  ]);
  // Mientras nadie toque un monto, las cuotas se reparten solas y siguen al total.
  const [repartoAutomatico, setRepartoAutomatico] = useState(true);
  const [error, setError] = useState<string>();
  const [emitiendo, iniciar] = useTransition();

  const serieActual = series.find((s) => s.codigo === serie);
  const esFactura = serieActual?.tipo === "Factura";
  const vaPorResumen = !esFactura && boletasPorResumen;
  const clientesPermitidos = esFactura
    ? clientes.filter((c) => c.tipoDocumento === "Ruc")
    : clientes;
  const cliente = clientes.find((c) => c.id === clienteId);

  const calculo = useMemo(() => {
    const filas = lineas.map((l) => {
      const producto = productos.find((p) => p.id === l.productoId);
      const cantidad = Number(l.cantidad.replace(",", "."));
      if (!producto || !(cantidad > 0))
        return { producto, cantidad, valorVenta: 0, igv: 0 };
      // Igual que el backend: solo lo gravado lleva IGV, y se cobra cantidad × precio con IGV.
      const { valorVenta, igv } = montosLinea(
        producto.afectacion,
        cantidad,
        producto.valorUnitario,
        producto.precioUnitario,
      );
      return { producto, cantidad, valorVenta, igv };
    });
    const operaciones = (Object.keys(AFECTACIONES) as Afectacion[]).map(
      (a) => ({
        afectacion: a,
        valor: redondear(
          filas.reduce(
            (s, f) => s + (f.producto?.afectacion === a ? f.valorVenta : 0),
            0,
          ),
        ),
      }),
    );
    const valor = redondear(operaciones.reduce((s, o) => s + o.valor, 0));
    const igv = redondear(filas.reduce((s, f) => s + f.igv, 0));
    return { filas, operaciones, igv, total: redondear(valor + igv) };
  }, [lineas, productos]);

  // El límite es en soles y el sistema no lleva tipo de cambio: en dólares la boleta siempre identifica al comprador.
  const boletaSinDocumentoExcedida =
    !esFactura &&
    cliente?.tipoDocumento === "SinDocumento" &&
    (moneda !== "PEN" || calculo.total > LIMITE_BOLETA_SIN_DOCUMENTO);
  const avisoBoleta =
    moneda === "PEN"
      ? `Una boleta mayor a S/ ${LIMITE_BOLETA_SIN_DOCUMENTO} debe identificar al comprador con DNI o RUC.`
      : `Una boleta en dólares debe identificar al comprador con DNI o RUC: el límite es de S/ ${LIMITE_BOLETA_SIN_DOCUMENTO} y el sistema no lleva tipo de cambio.`;

  // La detracción solo cabe en facturas en soles de más de S/ 700; si deja de caber, se ignora lo elegido.
  const admiteDetraccion =
    esFactura && moneda === "PEN" && calculo.total > MINIMO_DETRACCION;
  const servicio = admiteDetraccion
    ? servicios.find((s) => s.codigo === codigoDetraccion)
    : undefined;
  const montoDetraccion = servicio
    ? redondear((calculo.total * servicio.porcentaje) / 100)
    : 0;

  // Al crédito, las cuotas suman lo que el cliente paga a la empresa: el total menos la detracción.
  const pendiente = redondear(calculo.total - montoDetraccion);
  const credito = esFactura && alCredito;
  const montosCuotas = repartoAutomatico
    ? repartir(pendiente, cuotas.length)
    : cuotas.map((q) => aNumero(q.monto));
  const sumaCuotas = redondear(
    montosCuotas.reduce((s, m) => s + (Number.isFinite(m) ? m : 0), 0),
  );

  const editarCuota = (clave: number, cambios: Partial<CuotaEditable>) => {
    const cambiar = (qs: CuotaEditable[]) =>
      qs.map((q) => (q.clave === clave ? { ...q, ...cambios } : q));
    if (cambios.monto === undefined) return setCuotas(cambiar);
    // El primer monto que se escribe a mano fija los demás tal como se ven.
    setCuotas(
      cambiar(
        repartoAutomatico
          ? cuotas.map((q, i) => ({ ...q, monto: montosCuotas[i].toFixed(2) }))
          : cuotas,
      ),
    );
    setRepartoAutomatico(false);
  };

  const agregarCuota = () => {
    const ultima = cuotas[cuotas.length - 1]?.vencimiento || hoy;
    setCuotas((qs) => [
      ...qs,
      {
        clave: Math.max(...qs.map((q) => q.clave)) + 1,
        vencimiento: sumarDias(ultima, 30),
        monto: "",
      },
    ]);
    setRepartoAutomatico(true);
  };

  const quitarCuota = (clave: number) => {
    setCuotas((qs) => qs.filter((q) => q.clave !== clave));
    setRepartoAutomatico(true);
  };

  const cambiarMoneda = (nueva: Moneda) => {
    setMoneda(nueva);
    // Las líneas con productos de la otra moneda se vacían; no se mezclan monedas.
    setLineas((ls) =>
      ls.map((l) =>
        productos.find((p) => p.id === l.productoId)?.moneda === nueva
          ? l
          : { ...l, productoId: "" },
      ),
    );
  };

  const cambiarSerie = (codigo: string) => {
    setSerie(codigo);
    const nueva = series.find((s) => s.codigo === codigo);
    if (nueva?.tipo === "Factura" && cliente && cliente.tipoDocumento !== "Ruc")
      setClienteId("");
  };

  const actualizar = (clave: number, cambios: Partial<Linea>) =>
    setLineas((ls) =>
      ls.map((l) => (l.clave === clave ? { ...l, ...cambios } : l)),
    );

  const validar = (): string | undefined => {
    if (!serieActual) return "Elige una serie.";
    if (!cliente)
      return esFactura ? "Elige un cliente con RUC." : "Elige un cliente.";
    if (calculo.filas.some((f) => !f.producto))
      return "Cada línea debe tener un producto.";
    if (calculo.filas.some((f) => !(f.cantidad > 0)))
      return "Las cantidades deben ser mayores que cero.";
    if (boletaSinDocumentoExcedida) return avisoBoleta;
    if (servicio && !cuentaDetracciones)
      return "Registra primero la cuenta de detracciones de la empresa.";
    if (credito) {
      if (cuotas.some((q) => !q.vencimiento))
        return "Cada cuota debe tener fecha de vencimiento.";
      if (cuotas.some((q) => q.vencimiento <= hoy))
        return "Las cuotas deben vencer después de hoy, la fecha de emisión.";
      if (
        cuotas.some(
          (q, i) => i > 0 && q.vencimiento <= cuotas[i - 1].vencimiento,
        )
      )
        return "Cada cuota debe vencer después de la anterior.";
      if (montosCuotas.some((m) => !(m > 0)))
        return "Cada cuota debe ser mayor que cero.";
      if (sumaCuotas !== pendiente)
        return `Las cuotas suman ${formatoMonto(sumaCuotas, moneda)} y deben sumar ${formatoMonto(pendiente, moneda)}.`;
    }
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
        items: calculo.filas.map((f) => ({
          productoId: f.producto!.id,
          cantidad: f.cantidad,
        })),
        detraccion: servicio?.codigo,
        cuotas: credito
          ? cuotas.map((q, i) => ({
              monto: montosCuotas[i],
              vencimiento: q.vencimiento,
            }))
          : undefined,
        enviarAhora: enviarAhora && !vaPorResumen,
      });
      if (r?.error) setError(r.error);
    });
  };

  return (
    <form
      onSubmit={emitir}
      className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_320px]"
    >
      <div className="space-y-6">
        <fieldset className="tarjeta p-5">
          <legend className="sr-only">Tipo de comprobante</legend>
          <p className="etiqueta">Tipo de comprobante</p>
          <div className="grid gap-3 sm:grid-cols-2">
            {series.map((s) => (
              <label
                key={s.codigo}
                className={`cursor-pointer rounded-[4px] border p-4 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                  serie === s.codigo
                    ? "border-tinta bg-tinta/5 shadow-[inset_3px_0_0_var(--color-sello)]"
                    : "border-renglon hover:border-tinta/50"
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
                <span className="block font-semibold text-texto">
                  {s.tipo === "Factura" ? "Factura" : "Boleta de venta"}
                </span>
                <span className="mt-1 block text-sm text-texto-suave">
                  Le toca el número
                </span>
                <span className="numero block text-xl font-bold text-numeradora">
                  {s.codigo}-{s.ultimoCorrelativo + 1}
                </span>
              </label>
            ))}
          </div>
        </fieldset>

        <section className="tarjeta p-5">
          <div className="mb-1 flex items-baseline justify-between">
            <label htmlFor={`${idBase}-cliente`} className="etiqueta">
              Cliente{" "}
              {esFactura && (
                <span className="font-normal text-texto-suave">
                  (solo con RUC)
                </span>
              )}
            </label>
            <Link href="/clientes" className="enlace text-sm">
              Registrar cliente
            </Link>
          </div>
          <select
            id={`${idBase}-cliente`}
            className="campo"
            value={clienteId}
            onChange={(e) =>
              setClienteId(e.target.value ? Number(e.target.value) : "")
            }
          >
            <option value="">Elige un cliente…</option>
            {clientesPermitidos.map((c) => (
              <option key={c.id} value={c.id}>
                {c.razonSocial}
                {c.tipoDocumento !== "SinDocumento" &&
                  `, ${TIPOS_DOCUMENTO[c.tipoDocumento]} ${c.numeroDocumento}`}
              </option>
            ))}
          </select>
          {cliente?.direccion && (
            <p className="mt-2 text-[13px] text-texto-suave">
              {cliente.direccion}
            </p>
          )}
        </section>

        <section className="tarjeta overflow-x-auto">
          <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 border-b border-renglon px-5 py-3">
            <h2 className="font-bold text-texto">Productos</h2>
            {monedasConProductos.length > 1 && (
              <fieldset className="flex items-center gap-2 text-sm">
                <legend className="sr-only">Moneda del comprobante</legend>
                <span className="text-texto-suave" aria-hidden>
                  Se cobra en
                </span>
                <span className="inline-flex rounded-[4px] border border-renglon p-0.5">
                  {monedasConProductos.map((m) => (
                    <label
                      key={m}
                      className={`cursor-pointer rounded-[3px] px-2.5 py-1 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                        moneda === m
                          ? "bg-tinta font-semibold text-hoja"
                          : "text-texto-suave hover:text-texto"
                      }`}
                    >
                      <input
                        type="radio"
                        name="moneda"
                        value={m}
                        checked={moneda === m}
                        onChange={() => cambiarMoneda(m)}
                        className="sr-only"
                      />
                      <span className="monto">{MONEDAS[m].simbolo}</span>{" "}
                      {MONEDAS[m].nombre.toLowerCase()}
                    </label>
                  ))}
                </span>
              </fieldset>
            )}
            <Link href="/productos" className="enlace text-sm">
              Registrar producto
            </Link>
          </div>
          <table className="libro [&_td]:px-3 [&_th]:px-3">
            <thead>
              <tr>
                <th>Producto</th>
                <th className="w-24">Cantidad</th>
                <th className="w-28 text-right">P. unit.</th>
                <th className="w-28 text-right">Importe</th>
                <th className="w-10">
                  <span className="sr-only">Quitar</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {lineas.map((l, i) => {
                const fila = calculo.filas[i];
                return (
                  <tr key={l.clave}>
                    <td>
                      <select
                        aria-label={`Producto de la línea ${i + 1}`}
                        className="campo min-w-52"
                        value={l.productoId}
                        onChange={(e) =>
                          actualizar(l.clave, {
                            productoId: e.target.value
                              ? Number(e.target.value)
                              : "",
                          })
                        }
                      >
                        <option value="">Elige un producto…</option>
                        {productosDeLaMoneda.map((p) => (
                          <option key={p.id} value={p.id}>
                            {p.descripcion} ({p.codigo})
                            {p.afectacion !== "Gravado" &&
                              `, ${AFECTACIONES[p.afectacion].nombre.toLowerCase()}`}
                          </option>
                        ))}
                      </select>
                    </td>
                    <td>
                      <div className="flex items-center gap-1.5">
                        <input
                          aria-label={`Cantidad de la línea ${i + 1}`}
                          className="campo monto text-right"
                          inputMode="decimal"
                          value={l.cantidad}
                          onChange={(e) =>
                            actualizar(l.clave, { cantidad: e.target.value })
                          }
                        />
                      </div>
                      {fila.producto && (
                        <span className="mt-0.5 block text-right text-[13px] text-texto-suave">
                          {UNIDADES[fila.producto.unidadMedida] ??
                            fila.producto.unidadMedida}
                        </span>
                      )}
                    </td>
                    <td className="monto text-right whitespace-nowrap text-texto-suave">
                      {fila.producto
                        ? formatoMonto(fila.producto.precioUnitario, moneda)
                        : "—"}
                    </td>
                    <td className="monto text-right whitespace-nowrap font-semibold">
                      {fila.valorVenta
                        ? formatoMonto(fila.valorVenta + fila.igv, moneda)
                        : "—"}
                    </td>
                    <td className="text-center">
                      <button
                        type="button"
                        onClick={() =>
                          setLineas((ls) =>
                            ls.filter((x) => x.clave !== l.clave),
                          )
                        }
                        disabled={lineas.length === 1}
                        aria-label={`Quitar la línea ${i + 1}`}
                        className="rounded p-1 text-texto-suave hover:bg-papel hover:text-rechazado disabled:invisible"
                      >
                        ✕
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <div className="border-t border-renglon px-5 py-3">
            <button
              type="button"
              className="enlace text-sm"
              onClick={() =>
                setLineas((ls) => [
                  ...ls,
                  {
                    clave: Math.max(...ls.map((x) => x.clave)) + 1,
                    productoId: "",
                    cantidad: "1",
                  },
                ])
              }
            >
              Agregar otra línea
            </button>
          </div>
        </section>

        {esFactura && (
          <section className="tarjeta overflow-x-auto">
            <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 px-5 py-3">
              <div>
                <h2 className="font-bold text-texto">Forma de pago</h2>
                <p className="text-[13px] text-texto-suave">
                  {credito
                    ? "Cada cuota va en la factura con su fecha de vencimiento."
                    : "El cliente paga todo al recibir la factura."}
                </p>
              </div>
              <fieldset className="text-sm">
                <legend className="sr-only">Forma de pago</legend>
                <span className="inline-flex rounded-[4px] border border-renglon p-0.5">
                  {[
                    { valor: false, texto: "Al contado" },
                    { valor: true, texto: "Al crédito" },
                  ].map((o) => (
                    <label
                      key={o.texto}
                      className={`cursor-pointer rounded-[3px] px-3 py-1 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                        alCredito === o.valor
                          ? "bg-tinta font-semibold text-hoja"
                          : "text-texto-suave hover:text-texto"
                      }`}
                    >
                      <input
                        type="radio"
                        name="forma-pago"
                        checked={alCredito === o.valor}
                        onChange={() => setAlCredito(o.valor)}
                        className="sr-only"
                      />
                      {o.texto}
                    </label>
                  ))}
                </span>
              </fieldset>
            </div>

            {credito && (
              <>
                <table className="libro border-t border-renglon [&_td]:px-3 [&_th]:px-3">
                  <thead>
                    <tr>
                      <th className="w-16">Cuota</th>
                      <th>Vence</th>
                      <th className="w-36 text-right">Monto</th>
                      <th className="w-10">
                        <span className="sr-only">Quitar</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {cuotas.map((q, i) => (
                      <tr key={q.clave}>
                        <td className="numero text-texto-suave">
                          {String(i + 1).padStart(3, "0")}
                        </td>
                        <td>
                          <input
                            type="date"
                            aria-label={`Vencimiento de la cuota ${i + 1}`}
                            className="campo monto max-w-44"
                            min={sumarDias(hoy, 1)}
                            value={q.vencimiento}
                            onChange={(e) =>
                              editarCuota(q.clave, {
                                vencimiento: e.target.value,
                              })
                            }
                          />
                        </td>
                        <td>
                          <input
                            aria-label={`Monto de la cuota ${i + 1}`}
                            className="campo monto text-right"
                            inputMode="decimal"
                            value={
                              repartoAutomatico
                                ? montosCuotas[i].toFixed(2)
                                : q.monto
                            }
                            onChange={(e) =>
                              editarCuota(q.clave, { monto: e.target.value })
                            }
                          />
                        </td>
                        <td className="text-center">
                          <button
                            type="button"
                            onClick={() => quitarCuota(q.clave)}
                            disabled={cuotas.length === 1}
                            aria-label={`Quitar la cuota ${i + 1}`}
                            className="rounded p-1 text-texto-suave hover:bg-papel hover:text-rechazado disabled:invisible"
                          >
                            ✕
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <div className="flex flex-wrap items-center justify-between gap-x-5 gap-y-2 border-t border-renglon px-5 py-3 text-sm">
                  <div className="flex flex-wrap gap-x-5 gap-y-1">
                    {cuotas.length < MAXIMO_CUOTAS && (
                      <button
                        type="button"
                        className="enlace"
                        onClick={agregarCuota}
                      >
                        Agregar cuota
                      </button>
                    )}
                    {!repartoAutomatico && (
                      <button
                        type="button"
                        className="enlace"
                        onClick={() => {
                          setRepartoAutomatico(true);
                          setError(undefined);
                        }}
                      >
                        Repartir en partes iguales
                      </button>
                    )}
                  </div>
                  <p
                    className={
                      sumaCuotas === pendiente
                        ? "text-texto-suave"
                        : "font-semibold text-numeradora"
                    }
                  >
                    Suman{" "}
                    <span className="monto font-semibold">
                      {formatoMonto(sumaCuotas, moneda)}
                    </span>{" "}
                    de{" "}
                    <span className="monto font-semibold">
                      {formatoMonto(pendiente, moneda)}
                    </span>
                    {servicio && ", el total menos la detracción"}
                  </p>
                </div>
              </>
            )}
          </section>
        )}
      </div>

      <aside className="xl:sticky xl:top-8 xl:self-start">
        <div className="tarjeta space-y-4 p-5">
          <h2 className="font-bold text-texto">Resumen</h2>
          <dl className="monto space-y-1.5 text-sm">
            {calculo.operaciones
              // La gravada va siempre; exonerada e inafecta, solo si hay.
              .filter((o) => o.afectacion === "Gravado" || o.valor > 0)
              .map((o) => (
                <div
                  key={o.afectacion}
                  className="flex justify-between text-texto-suave"
                >
                  <dt>{AFECTACIONES[o.afectacion].operacion}</dt>
                  <dd>{formatoMonto(o.valor, moneda)}</dd>
                </div>
              ))}
            <div className="flex justify-between text-texto-suave">
              <dt>IGV (18%)</dt>
              <dd>{formatoMonto(calculo.igv, moneda)}</dd>
            </div>
            <div className="flex justify-between border-t-[3px] border-double border-renglon pt-2 text-xl font-bold text-texto">
              <dt>Total</dt>
              <dd className="total-final">
                {formatoMonto(calculo.total, moneda)}
              </dd>
            </div>
          </dl>

          {credito && cuotas[0]?.vencimiento && (
            <p className="text-sm text-texto-suave">
              Al crédito en {cuotas.length}{" "}
              {cuotas.length === 1 ? "cuota" : "cuotas"}; la primera vence el{" "}
              <span className="monto text-texto">
                {formatoFecha(cuotas[0].vencimiento)}
              </span>
              .
            </p>
          )}

          {boletaSinDocumentoExcedida && <Aviso>{avisoBoleta}</Aviso>}

          {admiteDetraccion && (
            <div className="space-y-2 border-t border-renglon-suave pt-4">
              <label htmlFor={`${idBase}-detraccion`} className="etiqueta">
                Detracción
              </label>
              <select
                id={`${idBase}-detraccion`}
                className="campo"
                value={servicio?.codigo ?? ""}
                onChange={(e) => setCodigoDetraccion(e.target.value)}
              >
                <option value="">No está sujeta</option>
                {servicios.map((s) => (
                  <option key={s.codigo} value={s.codigo}>
                    {s.descripcion} ({s.porcentaje} %)
                  </option>
                ))}
              </select>
              {!servicio ? (
                <p className="text-[13px] text-texto-suave">
                  Pasa de S/ {MINIMO_DETRACCION}: si es un servicio sujeto al
                  SPOT, elige cuál.
                </p>
              ) : cuentaDetracciones ? (
                <p className="text-[13px] text-texto-suave">
                  El cliente deposita{" "}
                  <span className="monto font-semibold text-texto">
                    {formatoMonto(montoDetraccion)}
                  </span>{" "}
                  en la cuenta{" "}
                  <span className="monto whitespace-nowrap text-texto">
                    {cuentaDetracciones}
                  </span>{" "}
                  del Banco de la Nación y te paga el resto.
                </p>
              ) : (
                <Aviso>
                  La empresa no tiene cuenta de detracciones.{" "}
                  <Link href="/empresa" className="enlace">
                    Regístrala
                  </Link>{" "}
                  para emitir esta factura.
                </Aviso>
              )}
            </div>
          )}

          {vaPorResumen ? (
            <p className="text-sm text-texto-suave">
              Va a SUNAT en el resumen diario de hoy, junto con las demás
              boletas. Se envía desde{" "}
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
                <span className="block text-[13px] text-texto-suave">
                  Si no, se envía automáticamente en unos segundos.
                </span>
              </span>
            </label>
          )}

          {error && <Aviso>{error}</Aviso>}

          <button
            type="submit"
            className="boton w-full py-2.5"
            disabled={emitiendo}
          >
            {emitiendo
              ? "Emitiendo…"
              : `Emitir ${esFactura ? "factura" : "boleta"}`}
          </button>
          <p className="text-[13px] text-texto-suave">
            Al emitir se firma el comprobante y se consume el número. Un
            comprobante emitido no se puede editar.
          </p>
        </div>
      </aside>
    </form>
  );
}
