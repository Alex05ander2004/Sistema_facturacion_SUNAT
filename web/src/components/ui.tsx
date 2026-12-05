import { ESTADOS, type Estado } from "@/lib/formato";

/** Estado ante SUNAT como una marca de sello: borde y texto del mismo color, nunca solo color. */
export function EstadoSunat({ estado }: { estado: Estado }) {
  const e = ESTADOS[estado];
  return (
    <span
      title={e.ayuda}
      className={`inline-flex items-center gap-1.5 rounded-[3px] border px-1.5 py-px text-[13px] font-bold whitespace-nowrap ${e.clase}`}
    >
      <span aria-hidden className="size-1.5 rounded-full bg-current" />
      {e.etiqueta}
    </span>
  );
}

export function Encabezado({
  titulo,
  descripcion,
  children,
}: {
  titulo: string;
  descripcion?: string;
  children?: React.ReactNode;
}) {
  return (
    <header className="mb-7 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-[28px] leading-tight font-bold text-texto">{titulo}</h1>
        {descripcion && <p className="mt-1.5 max-w-[60ch] text-texto-suave">{descripcion}</p>}
      </div>
      {children && <div className="flex items-center gap-2">{children}</div>}
    </header>
  );
}

export function Aviso({ tipo = "error", children }: { tipo?: "error" | "info" | "ok"; children: React.ReactNode }) {
  const clase = {
    error: "border-rechazado bg-rechazado/6 text-rechazado",
    info: "border-tinta bg-tinta/5 text-tinta",
    ok: "border-aceptado bg-aceptado/6 text-aceptado",
  }[tipo];
  return (
    <div role={tipo === "error" ? "alert" : "status"} className={`rounded-r-[3px] border-l-4 px-4 py-3 text-[15px] ${clase}`}>
      {children}
    </div>
  );
}

/** Esqueleto de carga: renglones vacíos de la hoja. */
export function Cargando({ filas = 6 }: { filas?: number }) {
  return (
    <div className="tarjeta divide-y divide-renglon-suave" aria-busy="true" aria-label="Cargando">
      {Array.from({ length: filas }, (_, i) => (
        <div key={i} className="px-4 py-3">
          <div className="h-4 animate-pulse rounded-[2px] bg-renglon-suave" style={{ width: `${55 + ((i * 17) % 40)}%` }} />
        </div>
      ))}
    </div>
  );
}
