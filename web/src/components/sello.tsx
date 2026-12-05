/**
 * Sello morado, como los de oficina: avisa que todo se envía al ambiente de pruebas de SUNAT
 * y que los comprobantes no tienen valor tributario.
 */
export function SelloPruebas({ className = "" }: { className?: string }) {
  return (
    <p
      className={`inline-block -rotate-3 rounded-[5px] border-2 border-sello/80 px-2.5 py-1 text-center text-[13px] leading-tight font-bold text-sello/90 outline outline-offset-2 outline-sello/35 ${className}`}
    >
      Ambiente de pruebas
      <span className="block text-xs font-semibold">SUNAT beta, sin valor tributario</span>
    </p>
  );
}

/** Recuadro con el RUC, igual al de la cabecera de la factura impresa. */
export function RecuadroRuc({ ruc, children }: { ruc: string; children?: React.ReactNode }) {
  return (
    <div className="inline-block rounded-[3px] border-[1.5px] border-tinta text-center">
      <p className="numero px-3 pt-1.5 pb-1 text-sm font-bold text-texto">RUC {ruc}</p>
      {children && <p className="bg-tinta px-3 py-0.5 text-xs font-semibold text-hoja">{children}</p>}
    </div>
  );
}
