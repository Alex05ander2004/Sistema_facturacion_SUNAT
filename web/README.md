# Interfaz web

Next.js 16 (App Router) para emitir y consultar comprobantes. Habla con la API de facturación
solo desde el servidor (Server Components, Server Actions y un Route Handler para los archivos),
así que el navegador no necesita conocer la dirección de la API ni hay que configurar CORS.

```powershell
npm install
```
```powershell
npm run dev
```

Abre <http://localhost:3000>. La API debe estar corriendo en `http://localhost:5176`; para otra
dirección define la variable de entorno `API_URL`.

Sin sesión, cualquier página lleva a `/ingresar` (lo decide `src/proxy.ts`). El token de la API
vive en una cookie `httpOnly` y cada pedido a la API lo lleva; si la API responde 401, la web
vuelve a pedir el ingreso.

## Diseño

La dirección visual es "papel de columnas": el papel verde pálido de los cuadernos contables,
la tinta azul del formato impreso (la misma del PDF), el morado de los sellos y el rojo de la
numeradora de los talonarios. La pantalla de ingreso es una hoja de talonario con su talón y
línea perforada; la barra lateral repite esa perforación.

- Tipografía: Atkinson Hyperlegible Next, hecha para no confundir 0/O ni 1/l, y su versión
  Mono para números de comprobante y RUC.
- Tablas `.libro`: renglones verdes, doble raya bajo el encabezado y total con doble subrayado.
- Los colores y clases están en `src/app/globals.css`.

| Ruta | Qué hace |
|---|---|
| `/` | Comprobantes, con filtro por estado ante SUNAT |
| `/emitir` | Emitir factura o boleta, con totales calculados en vivo |
| `/comprobantes/[id]` | Detalle, respuesta de SUNAT, envío manual, PDF, XML y CDR |
| `/clientes`, `/productos` | Catálogos |
| `/ingresar` | Inicio de sesión |
| `/cuenta` | Datos de la sesión y cambio de contraseña |
| `/usuarios` | Alta, activación y desactivación de usuarios (solo administradores) |
