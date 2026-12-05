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

| Ruta | Qué hace |
|---|---|
| `/` | Comprobantes, con filtro por estado ante SUNAT |
| `/emitir` | Emitir factura o boleta, con totales calculados en vivo |
| `/comprobantes/[id]` | Detalle, respuesta de SUNAT, envío manual, PDF, XML y CDR |
| `/clientes`, `/productos` | Catálogos |
