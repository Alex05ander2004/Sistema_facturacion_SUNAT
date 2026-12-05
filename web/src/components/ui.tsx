import { ESTADOS, type Estado } from "@/lib/formato";

export function EstadoSunat({ estado }: { estado: Estado }) {
  const e = ESTADOS[estado];
  return (
    <span
      title={e.ayuda}
      className={`inline-flex items-center rounded-full px-2 py-0.5 text-xs font-medium ring-1 ring-inset ${e.clase}`}
    >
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
    <header className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight text-slate-900">{titulo}</h1>
        {descripcion && <p className="mt-1 text-sm text-slate-500">{descripcion}</p>}
      </div>
      {children && <div className="flex items-center gap-2">{children}</div>}
    </header>
  );
}

export function Aviso({ tipo = "error", children }: { tipo?: "error" | "info"; children: React.ReactNode }) {
  const clase =
    tipo === "error" ? "border-red-200 bg-red-50 text-red-800" : "border-marca-100 bg-marca-50 text-marca-800";
  return (
    <div role={tipo === "error" ? "alert" : "status"} className={`rounded-md border px-4 py-3 text-sm ${clase}`}>
      {children}
    </div>
  );
}

export function Cargando({ filas = 6 }: { filas?: number }) {
  return (
    <div className="tarjeta space-y-3 p-4" aria-busy="true" aria-label="Cargando">
      {Array.from({ length: filas }, (_, i) => (
        <div key={i} className="h-5 animate-pulse rounded bg-slate-100" />
      ))}
    </div>
  );
}
