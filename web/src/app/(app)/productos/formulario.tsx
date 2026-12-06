"use client";

import { useActionState, useState } from "react";
import { crearProducto, type Resultado } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { Afectacion } from "@/lib/api";
import { AFECTACIONES, formatoMonto, MONEDAS, type Moneda, redondear, TASA_IGV } from "@/lib/formato";

/**
 * Se pide el precio que ve el cliente (con IGV si es gravado) porque es como piensa un negocio;
 * el sistema guarda el valor sin IGV con 4 decimales, que es lo que va al XML.
 * En lo exonerado o inafecto no hay IGV: el precio es el valor.
 */
export function FormularioProducto() {
  const [precio, setPrecio] = useState("");
  const [moneda, setMoneda] = useState<Moneda>("PEN");
  const [afectacion, setAfectacion] = useState<Afectacion>("Gravado");
  const gravado = afectacion === "Gravado";
  const [estado, accion, guardando] = useActionState(async (previo: Resultado, datos: FormData) => {
    const r = await crearProducto(previo, datos);
    if (r?.ok) {
      setPrecio("");
      setMoneda("PEN");
      setAfectacion("Gravado");
    }
    return r;
  }, undefined);
  const v = estado?.valores ?? {};

  const precioNumero = Number(precio.replace(",", "."));
  const tasa = gravado ? TASA_IGV : 0;
  const valorUnitario = precioNumero > 0 ? Math.round((precioNumero / (1 + tasa)) * 10000) / 10000 : 0;
  const precioResultante = valorUnitario ? redondear(valorUnitario * (1 + tasa)) : 0;

  return (
    <form
      action={accion}
      className="tarjeta space-y-4 self-start p-5"
    >
      <h2 className="font-bold text-texto">Nuevo producto</h2>
      <div className="grid grid-cols-[1fr_7rem] gap-3">
        <div>
          <label htmlFor="codigo" className="etiqueta">
            Código
          </label>
          <input id="codigo" name="codigo" className="campo uppercase" required maxLength={30} defaultValue={v.codigo} />
        </div>
        <div>
          <label htmlFor="unidadMedida" className="etiqueta">
            Unidad
          </label>
          <select id="unidadMedida" name="unidadMedida" className="campo" defaultValue={v.unidadMedida ?? "NIU"}>
            <option value="NIU">Unidad</option>
            <option value="ZZ">Servicio</option>
          </select>
        </div>
      </div>
      <div>
        <label htmlFor="descripcion" className="etiqueta">
          Descripción
        </label>
        <input id="descripcion" name="descripcion" className="campo" required defaultValue={v.descripcion} />
      </div>
      <fieldset>
        <legend className="etiqueta">Se vende en</legend>
        <div className="grid grid-cols-2 gap-2">
          {(Object.keys(MONEDAS) as Moneda[]).map((m) => (
            <label
              key={m}
              className={`cursor-pointer rounded-[4px] border px-3 py-2 text-sm transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                moneda === m
                  ? "border-tinta bg-tinta/5 font-semibold text-texto shadow-[inset_3px_0_0_var(--color-sello)]"
                  : "border-renglon text-texto-suave hover:border-tinta/50"
              }`}
            >
              <input
                type="radio"
                name="moneda"
                value={m}
                checked={moneda === m}
                onChange={() => setMoneda(m)}
                className="sr-only"
              />
              <span className="monto">{MONEDAS[m].simbolo}</span> {MONEDAS[m].nombre}
            </label>
          ))}
        </div>
        <p className="ayuda">Un comprobante va en una sola moneda: solo lleva productos de esa moneda.</p>
      </fieldset>
      <fieldset>
        <legend className="etiqueta">Afectación al IGV</legend>
        <div className="grid grid-cols-3 gap-2">
          {(Object.keys(AFECTACIONES) as Afectacion[]).map((a) => (
            <label
              key={a}
              className={`cursor-pointer rounded-[4px] border px-3 py-2 text-center text-sm transition-colors has-focus-visible:outline-2 has-focus-visible:outline-sello ${
                afectacion === a
                  ? "border-tinta bg-tinta/5 font-semibold text-texto shadow-[inset_0_-3px_0_var(--color-sello)]"
                  : "border-renglon text-texto-suave hover:border-tinta/50"
              }`}
            >
              <input
                type="radio"
                name="afectacion"
                value={a}
                checked={afectacion === a}
                onChange={() => setAfectacion(a)}
                className="sr-only"
              />
              {AFECTACIONES[a].nombre}
            </label>
          ))}
        </div>
        <p className="ayuda">{AFECTACIONES[afectacion].ayuda}</p>
      </fieldset>
      <div>
        <label htmlFor="precio" className="etiqueta">
          {gravado ? "Precio de venta (con IGV)" : "Precio de venta (sin IGV)"}
        </label>
        <input
          id="precio"
          className="campo monto"
          inputMode="decimal"
          placeholder="0.00"
          required
          value={precio}
          onChange={(e) => setPrecio(e.target.value)}
        />
        <input type="hidden" name="valorUnitario" value={valorUnitario || ""} />
        {valorUnitario > 0 && gravado && (
          <p className="mt-1.5 text-[13px] text-texto-suave">
            Valor sin IGV:{" "}
            <span className="monto">
              {MONEDAS[moneda].simbolo} {valorUnitario.toFixed(4)}
            </span>
            {precioResultante !== redondear(precioNumero) && (
              <span className="block text-pendiente">
                Por redondeo, el precio quedará en {formatoMonto(precioResultante, moneda)}.
              </span>
            )}
          </p>
        )}
      </div>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="info">{estado.ok}</Aviso>}
      <button className="boton w-full" disabled={guardando}>
        {guardando ? "Guardando…" : "Registrar producto"}
      </button>
    </form>
  );
}
