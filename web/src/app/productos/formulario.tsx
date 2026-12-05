"use client";

import { useActionState, useState } from "react";
import { crearProducto, type Resultado } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import { formatoSoles, redondear, TASA_IGV } from "@/lib/formato";

/**
 * Se pide el precio que ve el cliente (con IGV) porque es como piensa un negocio;
 * el sistema guarda el valor sin IGV con 4 decimales, que es lo que va al XML.
 */
export function FormularioProducto() {
  const [precio, setPrecio] = useState("");
  const [estado, accion, guardando] = useActionState(async (previo: Resultado, datos: FormData) => {
    const r = await crearProducto(previo, datos);
    if (r?.ok) setPrecio("");
    return r;
  }, undefined);
  const v = estado?.valores ?? {};

  const precioNumero = Number(precio.replace(",", "."));
  const valorUnitario = precioNumero > 0 ? Math.round((precioNumero / (1 + TASA_IGV)) * 10000) / 10000 : 0;
  const precioResultante = valorUnitario ? redondear(valorUnitario * (1 + TASA_IGV)) : 0;

  return (
    <form
      action={accion}
      className="tarjeta space-y-4 self-start p-5"
    >
      <h2 className="text-sm font-medium text-slate-700">Nuevo producto</h2>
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
      <div>
        <label htmlFor="precio" className="etiqueta">
          Precio de venta (con IGV)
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
        {valorUnitario > 0 && (
          <p className="mt-1.5 text-xs text-slate-500">
            Valor sin IGV: <span className="monto">S/ {valorUnitario.toFixed(4)}</span>
            {precioResultante !== redondear(precioNumero) && (
              <span className="block text-amber-700">
                Por redondeo, el precio quedará en {formatoSoles(precioResultante)}.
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
