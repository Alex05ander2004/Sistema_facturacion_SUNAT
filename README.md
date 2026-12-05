# Facturación electrónica SUNAT

API en .NET para emitir facturas y boletas electrónicas de Perú. Calcula el IGV, asigna el número correlativo de cada serie, genera el XML en formato UBL 2.1 según la guía de SUNAT y lo firma digitalmente.

> Estado: **etapa 1 de 3**. La emisión, el XML y la firma funcionan. El envío a SUNAT y el PDF son las siguientes etapas (ver [Hoja de ruta](#hoja-de-ruta)).

## Qué resuelve

Un pequeño negocio necesita emitir comprobantes que SUNAT acepte. Eso implica más que guardar una venta:

- **Montos exactos.** El IGV se calcula por línea y se redondea a dos decimales, y los totales se suman desde las líneas ya redondeadas, que es como SUNAT los valida.
- **Numeración sin huecos ni repetidos.** Cada serie (F001, B001) lleva su correlativo. Con 50 emisiones simultáneas, el sistema entrega 50 números consecutivos.
- **Reglas tributarias.** Una factura solo se emite a un cliente con RUC; una boleta mayor a S/ 700 debe identificar al comprador.
- **Documento firmado.** El XML se firma con XMLDSig dentro de `ext:ExtensionContent`; si alguien cambia un monto después, la firma deja de ser válida.
- **Comprobante inmutable.** Se guarda una copia de los datos del cliente y del producto al momento de emitir: editar un precio después no cambia comprobantes pasados.

## Arquitectura

```
src/
  Facturacion.Domain          Entidades y reglas: Comprobante, Serie, Cliente, Producto, IGV
  Facturacion.Application     Caso de uso EmitirComprobante y las interfaces que necesita
  Facturacion.Infrastructure  EF Core + PostgreSQL, generador UBL 2.1, firma digital
  Facturacion.Api             Endpoints HTTP (Minimal APIs), OpenAPI y Scalar
tests/
  Facturacion.UnitTests       Reglas, montos, importe en letras, XML y firma
```

Las dependencias apuntan hacia adentro: el dominio no conoce la base de datos ni el formato XML.

### Decisiones

| Decisión | Por qué |
|---|---|
| `SELECT … FOR UPDATE` sobre la serie al emitir | Dos ventas simultáneas no pueden tomar el mismo número. La primera versión usaba solo concurrencia optimista y una prueba de carga mostró que fallaba con muchas emisiones a la vez; el bloqueo de fila pone en fila las emisiones de una misma serie sin afectar a las demás. |
| Índice único `(Serie, Correlativo)` | Segunda defensa: aunque fallara la lógica, la base no acepta números repetidos. |
| `MidpointRounding.AwayFromZero` | .NET redondea por defecto al par más cercano (2.345 → 2.34); SUNAT usa redondeo comercial (2.35). |
| Fecha en zona `America/Lima` | El servidor puede estar en UTC; a las 8 p. m. en Perú ya es otro día en UTC. |
| Excepción de dominio → 400 | Una regla incumplida es un error del cliente, se responde con el motivo y no ensucia los logs de errores. |

## Cómo ejecutarlo

Requisitos: .NET 10 SDK y Docker.

```powershell
docker compose up -d db
```
```powershell
dotnet run --project src/Facturacion.Api --launch-profile http
```

Abre <http://localhost:5176>: es la documentación interactiva (Scalar), desde donde puedes probar cada endpoint. Al arrancar en desarrollo se aplican las migraciones y se cargan datos de prueba ficticios: una empresa emisora, dos series, tres productos y tres clientes.

El archivo [`Facturacion.Api.http`](src/Facturacion.Api/Facturacion.Api.http) tiene ejemplos listos para Visual Studio o VS Code.

Para levantar la API también en Docker:

```powershell
docker compose --profile completo up --build
```

### Pruebas

```powershell
dotnet test
```

## Endpoints

| Método | Ruta | Qué hace |
|---|---|---|
| `POST` | `/api/comprobantes` | Emite una factura o boleta |
| `GET` | `/api/comprobantes` | Lista los comprobantes, del más reciente al más antiguo |
| `GET` | `/api/comprobantes/{id}` | Detalle con líneas, montos y hash de la firma |
| `GET` | `/api/comprobantes/{id}/xml` | XML firmado, con el nombre que exige SUNAT (`RUC-01-F001-1.xml`) |
| `GET`, `POST` | `/api/clientes`, `/api/productos` | Catálogos |
| `GET` | `/api/series`, `/api/emisor` | Configuración del emisor |

Ejemplo:

```json
POST /api/comprobantes
{
  "serie": "F001",
  "clienteId": 1,
  "items": [{ "productoId": 1, "cantidad": 2 }]
}
```

## Hoja de ruta

- [x] **Etapa 1: emisión.** Dominio, cálculo de IGV, correlativos concurrentes, XML UBL 2.1, firma digital, API, pruebas, Docker y CI.
- [ ] **Etapa 2: SUNAT.** Comprimir el XML en ZIP, enviarlo al servicio beta (`sendBill`), leer el CDR de respuesta y actualizar el estado. Reintentos en segundo plano para envíos fallidos.
- [ ] **Etapa 3: representación impresa.** PDF del comprobante con código QR y una interfaz web en Next.js.

Alcance actual: ventas internas gravadas con IGV en soles. Quedan fuera, por ahora, las operaciones exoneradas o inafectas, los descuentos, las notas de crédito y débito y otras monedas.

## Notas sobre SUNAT

- Los datos de prueba son ficticios: el RUC `20000000001` no pertenece a ninguna empresa.
- Sin certificado configurado, la API firma con un certificado autofirmado de prueba. En producción SUNAT exige un certificado digital emitido por una entidad acreditada; se configura con `Certificado:Ruta` y `Certificado:Clave`.
- La estructura del XML sigue la [guía de factura UBL 2.1 de SUNAT](https://cpe.sunat.gob.pe/sites/default/files/inline-files/guia%2Bxml%2Bfactura%2Bversion%202-1%2B1%2B0%20%282%29_0%20%282%29.pdf). Antes de la etapa 2 hay que validar el XML contra el servicio beta, que es la referencia definitiva (incluido el algoritmo de firma que acepta).

## Tecnologías

.NET 10 · ASP.NET Core Minimal APIs · Entity Framework Core · PostgreSQL · System.Security.Cryptography.Xml · xUnit · Docker · GitHub Actions
