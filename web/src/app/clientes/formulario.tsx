"use client";

import { useActionState, useState } from "react";
import { crearCliente } from "@/app/acciones";
import { Aviso } from "@/components/ui";
import type { TipoDocumento } from "@/lib/api";

const AYUDA: Record<TipoDocumento, string> = {
  Ruc: "11 dígitos, empieza con 10, 15, 17 o 20.",
  Dni: "8 dígitos.",
  SinDocumento: "Solo para boletas de hasta S/ 700.",
};

export function FormularioCliente() {
  const [estado, accion, guardando] = useActionState(crearCliente, undefined);
  const [tipo, setTipo] = useState<TipoDocumento>("Ruc");
  const v = estado?.valores ?? {};

  return (
    <form action={accion} className="tarjeta space-y-4 self-start p-5">
      <h2 className="text-sm font-medium text-slate-700">Nuevo cliente</h2>
      <div>
        <label htmlFor="tipoDocumento" className="etiqueta">
          Tipo de documento
        </label>
        <select
          id="tipoDocumento"
          name="tipoDocumento"
          className="campo"
          value={tipo}
          onChange={(e) => setTipo(e.target.value as TipoDocumento)}
        >
          <option value="Ruc">RUC</option>
          <option value="Dni">DNI</option>
          <option value="SinDocumento">Sin documento</option>
        </select>
      </div>
      {tipo !== "SinDocumento" && (
        <div>
          <label htmlFor="numeroDocumento" className="etiqueta">
            Número de {tipo === "Ruc" ? "RUC" : "DNI"}
          </label>
          <input
            id="numeroDocumento"
            name="numeroDocumento"
            className="campo monto"
            inputMode="numeric"
            maxLength={tipo === "Ruc" ? 11 : 8}
            required
            defaultValue={v.numeroDocumento}
          />
        </div>
      )}
      <p className="-mt-2 text-xs text-slate-500">{AYUDA[tipo]}</p>
      <div>
        <label htmlFor="razonSocial" className="etiqueta">
          {tipo === "Ruc" ? "Razón social" : "Nombre"}
        </label>
        <input id="razonSocial" name="razonSocial" className="campo" required maxLength={200} defaultValue={v.razonSocial} />
      </div>
      <div>
        <label htmlFor="direccion" className="etiqueta">
          Dirección <span className="font-normal text-slate-400">(opcional)</span>
        </label>
        <input id="direccion" name="direccion" className="campo" defaultValue={v.direccion} />
      </div>
      {estado?.error && <Aviso>{estado.error}</Aviso>}
      {estado?.ok && <Aviso tipo="info">{estado.ok}</Aviso>}
      <button className="boton w-full" disabled={guardando}>
        {guardando ? "Guardando…" : "Registrar cliente"}
      </button>
    </form>
  );
}
