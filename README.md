# Facturación electrónica SUNAT

[![CI](https://github.com/Alex05ander2004/Sistema_facturacion_SUNAT/actions/workflows/ci.yml/badge.svg)](https://github.com/Alex05ander2004/Sistema_facturacion_SUNAT/actions/workflows/ci.yml)

API en .NET para emitir facturas y boletas electrónicas de Perú. Calcula el IGV, asigna el número correlativo de cada serie, genera el XML en formato UBL 2.1 según la guía de SUNAT, lo firma digitalmente y lo envía a SUNAT, guardando la constancia de recepción (CDR). También genera la representación impresa en PDF con código QR.

> Estado: **etapas 1 a 22 completas**: emisión, firma, envío al servicio beta de SUNAT, PDF, interfaz web, inicio de sesión, pruebas de integración, consulta de CDR, notas de crédito (anulación, devolución y descuento) y de débito, comunicación de baja, resumen diario para anular boletas, ventas en dólares, operaciones exoneradas e inafectas, envío de boletas por resumen diario, panel de inicio con las ventas, detracciones, ventas al crédito en cuotas con su cobranza y ajustes, tipo de cambio del dólar, bonificaciones (operaciones gratuitas) y automatización con n8n (resumen diario y alertas por Telegram, datos para Power BI). Ver [Hoja de ruta](#hoja-de-ruta) para lo que sigue.

Para probarlo sin instalar nada más que Docker, ver [Demo en un comando](#demo-en-un-comando).

![Recorrido de 40 segundos: ingresar, emitir una factura con un producto de regalo, ver que SUNAT la acepta y emitir una nota de crédito que devuelve parte de la venta](docs/capturas/demo.gif)

En 40 segundos: se ingresa con la cuenta de demostración, se emite una factura con un café de regalo, el servicio beta de SUNAT la acepta, y una nota de crédito devuelve una de las tres horas de servicio y rebaja el saldo.

![Panel de inicio: cuadre del día y del mes, ventas de los últimos 30 días y lo que falta atender](docs/capturas/panel.png)

<table>
  <tr>
    <td width="50%"><img src="docs/capturas/comprobantes.png" alt="Lista de comprobantes, todos aceptados por SUNAT"></td>
    <td width="50%"><img src="docs/capturas/emitir.png" alt="Emisión de una factura con los totales calculados mientras se llenan las líneas"></td>
  </tr>
  <tr>
    <td>Comprobantes: filtros por estado y la respuesta de SUNAT de cada uno.</td>
    <td>Emisión: el número que le toca, el IGV y el total se calculan mientras se llenan las líneas.</td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/capturas/detalle.png" alt="Detalle de la factura F001-6 con la respuesta de SUNAT"></td>
    <td width="50%"><img src="docs/capturas/pdf.png" alt="Representación impresa en PDF de la factura F001-6, con código QR"></td>
  </tr>
  <tr>
    <td>Detalle: líneas, totales y la respuesta de SUNAT leída del CDR.</td>
    <td>Representación impresa en PDF, con el código QR y el valor resumen de la firma.</td>
  </tr>
</table>

## Qué resuelve

Un pequeño negocio necesita emitir comprobantes que SUNAT acepte. Eso implica más que guardar una venta:

- **Montos exactos.** El IGV se calcula por línea y se redondea a dos decimales, y los totales se suman desde las líneas ya redondeadas, que es como SUNAT los valida.
- **Numeración sin huecos ni repetidos.** Cada serie (F001, B001) lleva su correlativo. Con 50 emisiones simultáneas, el sistema entrega 50 números consecutivos.
- **Reglas tributarias.** Una factura solo se emite a un cliente con RUC; una boleta mayor a S/ 700 debe identificar al comprador.
- **Documento firmado.** El XML se firma con XMLDSig dentro de `ext:ExtensionContent`; si alguien cambia un monto después, la firma deja de ser válida.
- **Envío confiable a SUNAT.** El XML se comprime en ZIP y se envía por `sendBill`. Si SUNAT no responde, el comprobante queda pendiente y se reintenta solo, con esperas crecientes; nunca se envía dos veces a la vez.
- **Representación impresa.** PDF A4 con los datos del emisor y del cliente, el detalle, los totales, el importe en letras, el código QR con los campos que pide SUNAT y el valor resumen (hash de la firma). Indica si SUNAT ya lo aceptó.
- **Notas de crédito.** Una venta aceptada no se edita: se corrige con una nota de crédito que la anula, devuelve parte de ella o le hace un descuento, sin acreditar nunca más de lo vendido (ver abajo).
- **Notas de débito.** Los intereses por mora, un aumento de precio o una penalidad se cobran con una nota de débito sobre el comprobante, sin tocarlo.
- **Bajas.** Un comprobante que no debió emitirse se da de baja ante SUNAT dentro de los 7 días siguientes, sin emitir una nota de crédito: las facturas con una comunicación de baja y las boletas con el resumen diario.
- **Gravado, exonerado o inafecto.** Cada producto indica su afectación al IGV; solo lo gravado lleva IGV y un comprobante puede mezclarlas (ver abajo).
- **Soles o dólares.** Cada producto se vende en una moneda; el comprobante toma la de sus productos y no las mezcla (ver abajo).
- **Bonificaciones.** Un producto puede ir de regalo: figura con su valor, pero no se cobra ni entra en el total (ver abajo).
- **Comprobante inmutable.** Se guarda una copia de los datos del cliente y del producto al momento de emitir: editar un precio después no cambia comprobantes pasados.

## Arquitectura

```
src/
  Facturacion.Domain          Entidades y reglas: Comprobante, Serie, Cliente, Producto, IGV
  Facturacion.Application     Casos de uso EmitirComprobante y EnviarComprobante, y las interfaces que necesitan
  Facturacion.Infrastructure  EF Core + PostgreSQL, generador UBL 2.1, firma digital, cliente SOAP de SUNAT, envío automático y PDF
  Facturacion.Api             Endpoints HTTP (Minimal APIs), OpenAPI y Scalar
web/                          Interfaz web en Next.js
tests/
  Facturacion.UnitTests       Reglas, montos, importe en letras, XML, firma, respuestas de SUNAT, QR y PDF
```

Las dependencias apuntan hacia adentro: el dominio no conoce la base de datos ni el formato XML.

### Decisiones

| Decisión | Por qué |
|---|---|
| `SELECT … FOR UPDATE` sobre la serie al emitir | Dos ventas simultáneas no pueden tomar el mismo número. La primera versión usaba solo concurrencia optimista y una prueba de carga mostró que fallaba con muchas emisiones a la vez; el bloqueo de fila pone en fila las emisiones de una misma serie sin afectar a las demás. |
| Índice único `(Serie, Correlativo)` | Segunda defensa: aunque fallara la lógica, la base no acepta números repetidos. |
| `MidpointRounding.AwayFromZero` | .NET redondea por defecto al par más cercano (2.345 → 2.34); SUNAT usa redondeo comercial (2.35). |
| Línea gravada = cantidad × precio con IGV | El cliente ve y paga el precio con IGV. Si se redondearan valor e IGV por separado, un precio de S/ 100.00 (valor 84.7458) daría 84.75 + 15.26 = 100.01. El IGV es la diferencia entre el importe y el valor, siempre a menos de un céntimo del 18 %; si no, se calcula sobre el valor. El servicio beta de SUNAT aceptó así facturas, boletas y notas sin observaciones. |
| Fecha en zona `America/Lima` | El servidor puede estar en UTC; a las 8 p. m. en Perú ya es otro día en UTC. |
| Clasificar la respuesta de SUNAT por su código | 0 y 4000+ = aceptado; 2000–3999 = rechazado (el número queda usado); 0200–1999 = no recibido por un error del documento, reintentar no sirve; 0100–0199, red o timeout = falla temporal, se reintenta. |
| Reintentos con espera creciente (1, 2, 4… min, máx. 1 h) | Una caída de SUNAT no debe perder comprobantes ni saturar el servicio. Tras 10 intentos pasa a `Error` para revisión manual. |
| `FOR UPDATE` sobre el comprobante al enviarlo | El envío automático y un envío manual simultáneo no pueden mandar el mismo comprobante dos veces. |
| PDF generado al pedirlo, no guardado | Sale siempre del comprobante guardado (que no cambia), así que no hace falta almacenarlo, y refleja el estado actual ante SUNAT. |
| Excepción de dominio → 400 | Una regla incumplida es un error del cliente, se responde con el motivo y no ensucia los logs de errores. |

## Cómo ejecutarlo

### Demo en un comando

Solo necesitas Docker:

```powershell
docker compose --profile completo up --build
```

Abre <http://localhost:3000>. La pantalla de ingreso muestra la cuenta de demostración, con un botón que la llena por ti. La API queda en <http://localhost:8080>, con su documentación interactiva (Scalar).

- La base arranca con una empresa emisora, sus series, productos, clientes y una semana de ventas: 18 facturas y boletas emitidas entre hace seis días y hoy, tres en dólares (una boleta sin documento y una factura con detracción), una con detracción en soles, tres al crédito (una con una cuota ya vencida) y dos con regalos (una boleta que solo regala un libro y suma cero), con productos gravados, exonerados e inafectos. También trae los tipos de cambio de la semana; el de hoy se consulta a SUNAT al emitir la primera venta en dólares. Así el panel de inicio ya tiene historia.
- Esos comprobantes se envían solos al **servicio beta de SUNAT**, con el usuario público de pruebas `20000000001MODDATOS` / `moddatos`. En unos minutos pasan a **Aceptado** y tienen su CDR.
- El beta a veces responde HTTP 401 cuando recibe varios envíos seguidos. El comprobante sigue Pendiente y el envío automático lo reintenta al minuto; no hace falta hacer nada.
- La base de la demo usa el puerto 5434, el mismo que la de desarrollo: detén una antes de levantar la otra.
- Para borrar todo, datos incluidos: `docker compose --profile completo down -v`.
- Para sumar los flujos de n8n que avisan por Telegram, ver [Automatización con n8n](#automatización-con-n8n).

La clave de tokens y la cuenta que trae el `docker-compose.yml` son solo para uso local. En un servidor define `CLAVE_JWT`, `ADMIN_CORREO` y `ADMIN_CLAVE` como variables de entorno.

### Desarrollo

Requisitos: .NET 10 SDK y Docker.

```powershell
docker compose up -d db
```
```powershell
dotnet run --project src/Facturacion.Api --launch-profile http
```

Para la interfaz web, en otra terminal:

```powershell
npm --prefix web install
```
```powershell
npm --prefix web run dev
```

La web queda en <http://localhost:3000>. La API sola, en <http://localhost:5176>: es la documentación interactiva (Scalar), desde donde puedes probar cada endpoint. Al arrancar en desarrollo se aplican las migraciones y se cargan datos de prueba ficticios: una empresa emisora, sus series, seis productos (uno en dólares, uno exonerado y uno inafecto) y tres clientes.

Para entrar usa el administrador de desarrollo definido en [`appsettings.Development.json`](src/Facturacion.Api/appsettings.Development.json) (`Autenticacion:AdministradorInicial`). Se crea solo la primera vez, cuando la base no tiene usuarios. Cambia su contraseña en **Mi cuenta**.

En desarrollo los comprobantes van al **servicio beta de SUNAT** con el usuario `20000000001MODDATOS` y la clave `moddatos`. Cada 30 segundos un proceso en segundo plano envía los pendientes; para no esperar, usa `POST /api/comprobantes/{id}/enviar`.

### Configuración de SUNAT

| Clave | Valor por defecto | Para qué |
|---|---|---|
| `Sunat:Url` | servicio beta | En producción: `https://e-factura.sunat.gob.pe/ol-ti-itcpfegem/billService` |
| `Sunat:Usuario` | — | RUC seguido del usuario SOL (`20123456789USUARIO1`) |
| `Sunat:Clave` | — | Clave SOL. Usa variables de entorno o *user secrets*, nunca el repositorio |
| `Sunat:EnvioAutomatico` | `true` | Envío de pendientes en segundo plano |
| `Sunat:IntervaloSegundos` | `30` | Cada cuánto busca pendientes |
| `Sunat:TimeoutSegundos` | `30` | Espera máxima por la respuesta de SUNAT |
| `Sunat:UrlConsulta` | producción | Servicio `billConsultService` para la consulta de CDR |

#### Consulta de CDR

Cuando un envío termina en **Error** (por ejemplo, SUNAT responde 1033 "registrado previamente con otros datos" porque recibió el comprobante pero la respuesta se perdió), `POST /api/comprobantes/{id}/consultar-cdr` le pregunta a SUNAT por ese número con `getStatusCdr`. En la web es el botón **Consultar CDR en SUNAT** del detalle.

- Si SUNAT devuelve el CDR, se guarda y el estado pasa a Aceptado o Rechazado según el código del propio CDR. Antes se comprueba que el CDR sea de ese mismo número.
- Si no lo devuelve, el estado no cambia y se muestra el código y el mensaje de SUNAT.
- Solo para **facturas** en Error, o en Pendiente con algún intento previo. SUNAT no ofrece esta consulta para boletas.
- SUNAT solo ofrece este servicio **en producción** y con credenciales SOL reales. Con el usuario de pruebas `MODDATOS` responde "Authentication Failed", y la web lo explica así.

### Inicio de sesión

Todos los endpoints piden un token, salvo `/api/auth/ingresar`, `/api/emisor`, `/health` y la documentación. La web guarda el token en una cookie `httpOnly` y lo manda a la API en cada pedido; el navegador nunca lo ve.

- Contraseñas con PBKDF2 (hasher de ASP.NET Core Identity), mínimo 10 caracteres.
- Tras 5 intentos fallidos la cuenta se bloquea 15 minutos. Además, la API acepta como máximo 20 intentos de ingreso por minuto desde una misma dirección (configurable).
- Cambiar la contraseña o desactivar una cuenta cierra sus sesiones al instante: cada token lleva un sello que la API compara con la base en cada pedido.
- Tres roles: **Operador** (emite, envía, registra clientes y productos), **Administrador** (además gestiona usuarios) y **Consulta** (solo lee: cualquier pedido que no sea `GET` le responde 403). Consulta es para integraciones como [n8n](#automatización-con-n8n), que guardan la clave en otra herramienta.

| Clave | Valor por defecto | Para qué |
|---|---|---|
| `Autenticacion:ClaveJwt` | — | Firma de los tokens. Obligatoria, al menos 32 caracteres, secreta y aleatoria. La API no arranca sin ella |
| `Autenticacion:DuracionHoras` | `8` | Vigencia de una sesión |
| `Autenticacion:IngresosPorMinuto` | `20` | Intentos de ingreso por minuto desde una misma dirección |
| `Autenticacion:AdministradorInicial:Correo` y `:Clave` | — | Cuenta que se crea si la base no tiene usuarios |

En la web, la variable `COOKIE_INSEGURA=1` permite la cookie de sesión sin HTTPS. Úsala solo para probar en tu máquina; en un servidor la web debe ir detrás de HTTPS.

El archivo [`Facturacion.Api.http`](src/Facturacion.Api/Facturacion.Api.http) tiene ejemplos listos para Visual Studio o VS Code.

### Pruebas

```powershell
dotnet test
```

Hay dos proyectos:

- **`Facturacion.UnitTests`**: dominio, cálculo de montos, XML y firma, lectura de respuestas de SUNAT, PDF y reglas de sesión. No necesitan nada externo.
- **`Facturacion.IntegrationTests`**: la API real (con su `Program.cs`) sobre un PostgreSQL 17 que [Testcontainers](https://dotnet.testcontainers.org/) levanta en Docker y descarta al terminar. Necesitan Docker corriendo. SUNAT se reemplaza por un cliente falso, así que no dependen de internet.

Las de integración cubren lo que solo se ve con la base de verdad: permisos y sesiones de punta a punta, migraciones, 25 emisiones simultáneas en la misma serie sin números repetidos ni saltos, que un error de validación no consuma número, la firma del XML descargado, y que cinco envíos simultáneos del mismo comprobante lleguen a SUNAT una sola vez. Las dos pruebas de concurrencia fallan si se quita el bloqueo `FOR UPDATE`.

En cada push, [GitHub Actions](.github/workflows/ci.yml) compila con las advertencias como errores, corre los dos proyectos de pruebas (las de integración con el Docker del runner), pasa el lint y el build de la web y construye las dos imágenes Docker.

Para correr solo unas u otras:

```powershell
dotnet test tests/Facturacion.UnitTests
```
```powershell
dotnet test tests/Facturacion.IntegrationTests
```

### Notas de crédito

Se emiten desde el detalle de una factura o boleta **aceptada** por SUNAT. La nota es un comprobante más: se firma, se envía con `sendBill`, tiene su PDF y su CDR.

| Código (catálogo 09) | Motivo | Qué acredita |
|---|---|---|
| 01 | Anulación de la operación | Todo el comprobante |
| 02 | Anulación por error en el RUC | Todo el comprobante (solo facturas) |
| 04 | Descuento global | Un importe con IGV de todo el comprobante (solo facturas) |
| 05 | Descuento por ítem | Un importe con IGV de cada línea indicada (solo facturas) |
| 06 | Devolución total | Todo el comprobante |
| 07 | Devolución por ítem | Las cantidades que se indiquen de cada línea |
| 13 | Ajuste de montos y fechas de pago | Nada: cambia las cuotas de lo que falta cobrar de una factura al crédito |

- **Serie.** La nota lleva la letra del comprobante que modifica: FC01 para facturas y BC01 para boletas. La migración crea ambas series.
- **Saldo por línea.** Nunca se devuelve más de lo vendido. Las notas rechazadas por SUNAT no cuentan. Un motivo total solo cabe si el comprobante aún no tiene notas.
- **Descuentos.** Rebajan un importe sin devolver unidades. El importe se escribe con IGV, lo que el cliente deja de pagar: el valor sin IGV se redondea y el IGV es la diferencia, así la nota acredita exactamente lo escrito (el IGV puede diferir en un céntimo del 18 % exacto, dentro de la tolerancia de SUNAT). El descuento global va en una línea «Descuento global sobre F001-n»; el por ítem, en una línea «Descuento: …» por cada ítem rebajado, como una unidad de servicio (ZZ).
- **Saldo del comprobante.** Ninguna nota acredita más de lo que queda del original tras las anteriores, sea devolución o descuento. Un descuento debe ser menor que lo que queda (para acreditarlo todo está la anulación). Si una línea tuvo descuento, devolver todo lo que falta de ella acredita solo su saldo; devolver parte a precio completo, si supera ese saldo, no se permite. Un descuento global no es de ninguna línea: después, devolver todo lo vendido pasaría del saldo y el sistema lo rechaza.
- **Solo facturas.** El servicio beta acepta descuentos sobre boletas, pero con la observación 4367 («El tipo de nota de crédito 04, 05 y 08 no debería estar vinculado a una boleta»). Por eso el sistema los limita a facturas: en una boleta se devuelve o se anula.
- **Al céntimo.** La nota que devuelve lo último que queda de una línea se lleva exactamente el resto del valor y del IGV. Si cada nota se redondeara por separado, devolver 0.5 y luego 1 de una línea de 1.5 acreditaría un céntimo más de lo facturado.
- **Concurrencia.** Al emitir se bloquea el comprobante original. Dos notas simultáneas, aunque vayan en series distintas, no pueden devolver dos veces lo mismo; hay una prueba de integración que falla si se quita el bloqueo.
- El XML es un `CreditNote` UBL 2.1 con `DiscrepancyResponse` (motivo y sustento) y `BillingReference` (comprobante modificado). El servicio beta de SUNAT aceptó notas sobre factura y sobre boleta, totales y parciales, y descuentos globales y por ítem sobre facturas, con código 0.

### Notas de débito

Cobran un concepto que se suma a una factura o boleta **aceptada**: no reemplazan al original ni consumen su saldo, así que una nota de débito no impide anularlo después con una nota de crédito.

| Código (catálogo 10) | Motivo |
|---|---|
| 01 | Intereses por mora |
| 02 | Aumento en el valor |
| 03 | Penalidades / otros conceptos |

- **Conceptos libres.** Cada nota lleva uno o más conceptos con descripción, cantidad y valor unitario sin IGV; no salen del catálogo de productos.
- **Gravado, exonerado o inafecto, sin valor por defecto.** Quien emite decide en cada concepto si lleva IGV (afectación 10) o no (20, exonerado; 30, inafecto). La pantalla no deja emitir hasta que se elija: los intereses moratorios y las penalidades suelen ser inafectos, pero eso lo confirma el contador del negocio.
- **Serie.** FD01 para facturas y BD01 para boletas; la migración las crea.
- El XML es un `DebitNote` UBL 2.1: los totales van en `RequestedMonetaryTotal`, las líneas son `DebitNoteLine` con `DebitedQuantity` y lo inafecto suma en un subtotal aparte (tributo 9998, INA). El servicio beta de SUNAT aceptó notas gravadas, inafectas y mixtas, sobre factura y sobre boleta, con código 0.

### Bajas: comunicación de baja y resumen diario

Deja sin efecto un comprobante ya **aceptado** por SUNAT. Desde la web es el botón **Dar de baja** del detalle; el comprobante queda en estado *De baja* con un sello y su PDF lo indica.

- **Por dónde va.** Las facturas y sus notas (series F) van en una comunicación de baja `RA-AAAAMMDD-N` (`VoidedDocuments`), con el motivo. Las boletas y sus notas (series B) van en un resumen diario `RC-AAAAMMDD-N` (`SummaryDocuments` 1.1) con la línea en estado 3, anulado: cliente, importes por tipo de operación (01 gravada, 02 exonerada, 03 inafecta), IGV con su tasa y, en una nota, la boleta que modifica. El resumen no lleva motivo; queda solo en el sistema. Las boletas pueden informarse una por una con `sendBill` o, si la empresa lo elige, en el resumen diario (ver la sección siguiente).
- **Plazo.** Hasta 7 días calendario desde la emisión: una factura del 1 de diciembre se da de baja hasta el 8. Pasado el plazo, se anula con una nota de crédito. El sistema cuenta desde la emisión, la lectura más estricta de la norma: conviene confirmar el plazo vigente con el contador.
- **Notas primero.** Una factura con notas vigentes no se da de baja: primero se da de baja cada nota. Mientras una baja está en curso, el comprobante no admite notas.
- **Asíncrona.** RA y RC llevan correlativos separados que empiezan en 1 cada día; el RC lo comparten las bajas y los resúmenes que informan boletas. Se firman y se envían con `sendSummary`. SUNAT responde con un ticket y el sistema lo consulta con `getStatus`: enseguida y, si SUNAT sigue procesando (código 98), en segundo plano con esperas crecientes. Si SUNAT la rechaza o no se completa, el comprobante sigue vigente y se puede intentar de nuevo.
- **Concurrencia.** El correlativo del día se toma con un bloqueo de PostgreSQL y un índice único; el comprobante se bloquea al crear y al procesar la baja, así una nota y una baja simultáneas nunca se cruzan.
- Cada envío da de baja un solo comprobante. El servicio beta de SUNAT aceptó con código 0 bajas de facturas y de notas de débito (RA) y de boletas y notas de débito de boletas, gravadas e inafectas (RC). Sin la tasa del IGV en la línea, SUNAT rechaza el resumen con el error 2992.

### Boletas por resumen diario

Las boletas y sus notas (series B) pueden informarse a SUNAT juntas, una vez por día de emisión, en un resumen diario con las líneas en estado 1 (adicionar), en lugar de enviarse una por una con `sendBill`. Las facturas siempre van una por una.

- **Ajuste de la empresa.** El administrador elige en la web, en **Resumen diario**, entre *una por una* y *en el resumen diario* (`PUT /api/emisor/envio-boletas`). Cada comprobante guarda al emitirse el modo que le tocó: cambiar el ajuste no mueve lo ya emitido.
- **Cuándo sale.** Desde el día siguiente a la emisión, el envío automático arma y envía un resumen por cada fecha con boletas pendientes. Antes, el botón **Enviar el resumen de hoy** (o `POST /api/resumenes` con la fecha) lo manda cuando se quiera, por ejemplo al cerrar caja; lo que se emita después va en otro resumen.
- **Qué lleva.** Hasta 500 comprobantes de una misma fecha de emisión (`ReferenceDate`), primero las boletas y luego las notas, cada uno con su cliente, sus importes por tipo de operación, el IGV con su tasa y, en una nota, la boleta que modifica. Puede mezclar soles y dólares: cada línea lleva su moneda. Toma el siguiente `RC-AAAAMMDD-N` del día, compartido con los resúmenes de baja.
- **Respuesta.** Se envía con `sendSummary` y se consulta el ticket como en las bajas. Si SUNAT lo acepta, cada boleta queda *Aceptada* con la constancia del resumen. Si lo rechaza o no se completa, las boletas quedan en *Error* y fuera de todo resumen: el envío automático no las repite, para no insistir con algo que SUNAT rechaza, y desde la web se vuelven a informar cuando se corrige la causa.
- **Plazo.** Hasta 7 días calendario desde la emisión. La web muestra el plazo de cada fecha pendiente y lo resalta cuando quedan dos días o menos.
- Mientras una boleta espera su resumen no admite notas ni baja (todavía no está aceptada), y `POST /api/comprobantes/{id}/enviar` la rechaza con un mensaje que remite al resumen. El servicio beta de SUNAT aceptó con código 0 un resumen con tres boletas (una mixta gravada, exonerada e inafecta, una sin documento y una en dólares) y otro con una nota de crédito de boleta.

### Operaciones exoneradas e inafectas

Cada producto lleva su afectación al IGV (catálogo 07): gravado (10), exonerado (20) o inafecto (30).

- **Solo lo gravado lleva IGV.** En un producto exonerado o inafecto el precio de venta es el valor: la pantalla de productos pide el precio sin IGV y no lo divide entre 1.18.
- **Se pueden mezclar.** Una factura o boleta puede llevar líneas gravadas, exoneradas e inafectas. Los totales se separan en Op. gravada, Op. exonerada y Op. inafecta, en la web, en el PDF y en el XML.
- **XML.** Cada línea lleva su código de afectación (`TaxExemptionReasonCode`) y su tributo: 1000 IGV, 9997 EXO o 9998 INA. El documento suma un subtotal por tributo presente; el de IGV va aunque sea cero solo si no hay nada exonerado ni inafecto.
- **Notas y bajas.** Una nota de crédito que devuelve o descuenta una línea exonerada o inafecta no acredita IGV. Un concepto de nota de débito puede ser exonerado. En el resumen diario, lo exonerado va con el tipo de operación 02. Un descuento global sobre un comprobante que mezcla afectaciones se rechaza: hay que descontar cada línea.
- **Quién decide.** El sistema no sabe si un bien está en el apéndice I de la Ley del IGV ni si el emisor está en la Amazonía: la afectación la elige quien registra el producto, de preferencia con su contador.
- El servicio beta de SUNAT aceptó con código 0 y sin observaciones facturas mixtas y solo exoneradas, una boleta mixta, notas de crédito (devolución de una línea exonerada, descuento a una inafecta, descuento global sobre una exonerada), una nota de débito exonerada, una comunicación de baja y un resumen diario.

### Operaciones gratuitas (bonificaciones)

Una línea puede entregarse gratis: un regalo con la compra, una muestra o un producto que se obsequia sin venta. Al emitir, la web marca la línea como "De regalo, sin cobrar"; en la API es el campo `gratuita: true` del ítem.

- **Montos.** La línea va con su valor referencial (cantidad × valor unitario del producto) y el IGV que le correspondería, pero no se cobra: no entra en Op. gravada, en el IGV ni en el total. Va aparte, como Op. gratuita. El IGV de lo gravado regalado lo asume el vendedor.
- **Código.** La afectación de la línea depende del producto (catálogo 07): 15 si es gravado (bonificación), 21 si es exonerado (transferencia gratuita) y 31 si es inafecto (retiro por bonificación).
- **XML.** La línea lleva el valor referencial unitario (`PriceTypeCode` 02), precio cero y el tributo 9996 GRA; el documento suma un subtotal 9996 con lo regalado y su IGV, que no se cuenta en el impuesto total. Si todo es gratis, el total es cero y va la leyenda 1002 "Transferencia gratuita de un bien y/o servicio prestado gratuitamente", también en el PDF.
- **Notas.** Una anulación o devolución total copia las líneas gratuitas; devolver un regalo no acredita importe. Lo regalado no admite descuentos, y el descuento global solo mira las líneas cobradas.
- **Resumen diario.** Solo informa lo cobrado: el servicio de SUNAT rechaza el importe de operaciones gratuitas (tipo 05, error 2256).
- El servicio beta de SUNAT aceptó con código 0 y sin observaciones una factura con regalos gravados e inafectos, una boleta que solo regala un libro exonerado (total cero), una nota que devuelve solo los regalos, otra que devuelve lo cobrado y un regalo, y un resumen diario con una boleta con regalo.

### Monedas

El sistema emite en soles (PEN) y en dólares (USD), los códigos del catálogo 02 de SUNAT.

- **La moneda es del producto.** Cada producto se registra en soles o en dólares, con su precio en esa moneda. El precio no depende de un tipo de cambio: una licencia de US$ 100 se cobra US$ 100 cualquier día.
- **Una moneda por comprobante.** El comprobante toma la moneda de sus productos; mezclar soles y dólares se rechaza. En la web, la emisión pregunta en qué moneda se cobra y solo ofrece los productos de esa moneda.
- **Notas y bajas.** Las notas de crédito y débito heredan la moneda del comprobante que modifican. La comunicación de baja y el resumen diario llevan los importes en esa misma moneda.
- **XML y PDF.** `DocumentCurrencyCode` y cada `currencyID` van en la moneda del comprobante. El importe en letras cierra con «DÓLARES AMERICANOS» y el PDF muestra US$.
- **Boletas en dólares.** Una boleta sin identificar al comprador cabe hasta S/ 700: en dólares, el total se convierte con el tipo de cambio del día (ver abajo). Si no hay tipo de cambio, se pide DNI o RUC.
- El servicio beta de SUNAT aceptó, en dólares, una factura, una boleta (también una sin documento), notas de crédito (descuento y devolución) y de débito, una comunicación de baja y un resumen diario, todos con código 0 y sin observaciones.

### Detracciones

Una factura por un servicio sujeto al SPOT (Anexo 3) indica que el cliente debe depositar un porcentaje del total en la cuenta de detracciones del vendedor en el Banco de la Nación.

- **Cuándo.** Solo facturas de más de S/ 700; en dólares, el total se convierte con el tipo de cambio del día. Al emitir, la web pregunta por el servicio cuando la factura pasa ese monto; en la API es el campo opcional `detraccion` con el código del catálogo 54 (por ejemplo `037`).
- **Servicios y porcentajes.** Diez numerales del Anexo 3: 4 % en construcción, 10 % en arrendamiento de bienes muebles, movimiento de carga, comisión mercantil, fabricación por encargo y transporte de personas, y 12 % en intermediación laboral, mantenimiento y reparación, otros servicios empresariales y demás servicios gravados. Los bienes (Anexos 1 y 2) y el transporte de carga, que usa valores referenciales, quedan fuera.
- **Cuenta.** El administrador la registra en **Empresa**. Cada factura guarda la cuenta que tenía la empresa al emitirla, así que cambiarla no altera lo ya emitido.
- **XML.** Tipo de operación `1001`, leyenda `2006` "Operación sujeta a detracción", `PaymentMeans` con la cuenta (medio de pago `001`, depósito en cuenta) y `PaymentTerms` con el código, el porcentaje y el monto, siempre en soles.
- **PDF y web.** La representación impresa y el detalle muestran el servicio, el porcentaje, el monto y la cuenta.
- **Dólares.** La detracción se calcula y se informa en soles: el total convertido al tipo de cambio por el porcentaje (US$ 300 a 3.478 al 12 % son S/ 125.21). Las cuotas y lo que falta cobrar siguen en dólares: el total menos la detracción convertida de vuelta (US$ 36.00).
- El servicio beta de SUNAT aceptó facturas con detracción de S/ 815.00 y S/ 900.00 y una de US$ 300.00 con S/ 125.21 de detracción (servicio 037, 12 %), con código 0 y sin observaciones.

### Tipo de cambio

Las ventas en dólares guardan el tipo de cambio venta del día en que se emiten. Con él se comparan en soles los límites de SUNAT y se calcula la detracción.

- **De dónde sale.** SUNAT publica cada día el tipo de cambio compra y venta en `https://www.sunat.gob.pe/a/txt/tipoCambio.txt`, sin clave. La primera venta en dólares del día lo consulta y lo guarda; las siguientes usan el guardado. Si SUNAT no responde, el administrador lo registra a mano en **Empresa**.
- **Fines de semana y feriados.** SUNAT no publica esos días: rige el último publicado, hasta siete días atrás. Sin ninguno en ese plazo, la boleta en dólares sin documento y la detracción en dólares se rechazan con un mensaje que remite a Empresa.
- **Lo emitido no cambia.** Cada comprobante guarda su tipo de cambio, y sus notas de crédito y débito heredan el del comprobante que modifican. Registrar otro valor para un día ya pasado solo afecta lo que se emita después.
- **Web y PDF.** Al emitir en dólares, el resumen muestra el total en soles y de dónde salió el tipo de cambio. El detalle y la representación impresa lo muestran, y el panel suma las ventas del día y del mes en soles.

### Ventas al crédito

Una factura se paga al contado o al crédito en cuotas, cada una con su monto y su fecha de vencimiento (RS 193-2020/SUNAT).

- **Cuándo.** Solo facturas, de 1 a 24 cuotas. Cada cuota vence después de la emisión y de la anterior, y entre todas suman el monto neto pendiente: el total, o el total menos la detracción si la hay. En la API es el campo opcional `cuotas` (`[{ "monto": 300, "vencimiento": "2027-01-05" }]`); sin él, la factura es al contado.
- **Web.** Al emitir una factura, "Forma de pago" cambia a Al crédito. Las cuotas se reparten solas en partes iguales hasta que se escribe un monto a mano, y debajo se ve cuánto suman contra lo que deben sumar.
- **XML.** `PaymentTerms` con `FormaPago` / `Credito` y el monto neto pendiente, y después uno por cuota (`Cuota001`, `Cuota002`…) con su monto y `PaymentDueDate`. El PDF muestra la forma de pago y la tabla de cuotas.
- **Cobros.** SUNAT no recibe los cobros: el sistema los registra por cuota para saber qué falta cobrar. Desde el detalle se marca una cuota como cobrada o se deshace el cobro; una factura rechazada o dada de baja no tiene nada que cobrar.
- **Panel.** "Por cobrar" muestra lo pendiente por moneda, cuánto ya venció y las cuotas vencidas o que vencen en los próximos 30 días.
- **Notas de crédito.** Una devolución, un descuento o una anulación rebajan lo que falta cobrar, empezando por la última cuota: el detalle muestra cuánto rebajó la nota y lo que queda de cada cuota.
- **Ajuste de cuotas (motivo 13).** Para cambiar montos o fechas de lo que falta cobrar se emite una nota de crédito con importes en cero y el nuevo cronograma (`PaymentTerms` con el nuevo monto neto pendiente y las cuotas). Sus cuotas suman lo que falta cobrar y reemplazan a las que no se cobraron; lo cobrado antes queda como historia. La web la abre desde "Cambiar cuotas o fechas", con el cronograma vigente ya cargado. Si la nota se rechaza o se da de baja, vuelve a regir el cronograma anterior.
- El servicio beta de SUNAT aceptó facturas al crédito de una y dos cuotas, también una con detracción, una nota de ajuste que pasa dos cuotas a tres y una devolución sobre una factura al crédito, con código 0 y sin observaciones.

## Automatización con n8n

Dos flujos de [n8n](https://n8n.io) usan la API como lo haría cualquier otra herramienta: inician sesión, leen el panel y avisan por Telegram. No emiten ni cambian nada: entran con una cuenta de **solo consulta**.

![El flujo Alerta de pendientes en el editor de n8n, con cada paso en verde tras ejecutarse](docs/capturas/n8n-flujo.png)

**Resumen diario de ventas.** Todos los días a las 7 p. m., hora de Lima:

1. Inicia sesión en la API y lee el panel de inicio.
2. Manda por Telegram lo vendido hoy y en el mes (en soles, en dólares y todo en soles), lo que falta cobrar con las próximas cuotas y lo pendiente con SUNAT.
3. Agrega la fila del día a `n8n/datos/ventas_diarias.csv`: fecha, comprobantes, ventas e IGV en soles y en dólares, total en soles y lo que falta cobrar en cada moneda. Si corre dos veces el mismo día, reemplaza la fila en vez de duplicarla.

**Alerta de pendientes.** Cada 30 minutos revisa lo que falta atender: comprobantes rechazados, con error o sin enviar, y boletas de días anteriores que no se informaron en el resumen diario. Si todo está al día, termina sin escribir. Si hay algo nuevo, manda un solo mensaje con el número de cada comprobante, lo que respondió SUNAT y qué hacer.

- **Solo lo nuevo.** El paso "Quitar lo ya avisado" recuerda cada aviso: el mismo problema no se repite cada media hora. Un comprobante vuelve a avisar si cambia de estado, y unas boletas, cuando llega el último día de su plazo.
- **Sin falsas alarmas.** Una factura recién emitida sale sola en segundos: solo avisa si ya falló un intento de envío o es de un día anterior. Las boletas de hoy tampoco, porque se informan mañana.

<img src="docs/capturas/n8n-telegram.png" width="380" alt="Mensajes del bot en Telegram: el resumen de ventas del día y una alerta de una factura que no llegó a SUNAT">

### Cómo levantarlo

1. **Crea el bot.** En Telegram, escribe a [@BotFather](https://t.me/BotFather), manda `/newbot` y sigue los pasos. Al final te da un token como `123456789:AA...`.
2. **Escríbele.** Abre tu bot y mándale cualquier mensaje: un bot no puede escribir primero.
3. **Configura.** Copia [`.env.example`](.env.example) como `.env` en la misma carpeta (git no lo sube) y pega el token en `TELEGRAM_BOT_TOKEN`.
4. **Saca tu chat id.** Abre `https://api.telegram.org/bot<tu token>/getUpdates` en el navegador: es el número que aparece en `"chat":{"id":...}`. Pégalo en `TELEGRAM_CHAT_ID`.
5. **Levanta la demo con n8n:**

   ```powershell
   docker compose --profile completo --profile automatizacion up --build
   ```

6. **Ábrelo.** Entra a <http://localhost:5678> con `demo@n8n.local` / `Demo-n8n-2026`. Los dos flujos ya están importados y publicados: corren solos según su horario. Para verlos funcionar sin esperar, abre uno y pulsa **Execute**.

Sin el perfil `automatizacion`, n8n no arranca y la demo queda igual que antes. Si cambias el `.env` con n8n ya levantado, recréalo con `docker compose --profile completo --profile automatizacion up -d n8n`.

### Dónde queda cada cosa

| Qué | Dónde | Por qué |
|---|---|---|
| Los flujos | [`n8n/flujos`](n8n/flujos), en JSON | Se importan solos la primera vez; en otro n8n, con **Import from file** |
| Token del bot | `.env`, en `TELEGRAM_BOT_TOKEN` | n8n lo pone en la credencial "Bot de Telegram" al usarla (`CREDENTIALS_OVERWRITE_DATA`). Ni los flujos ni la credencial importada lo traen |
| Chat de Telegram, dirección y cuenta de la API | `.env` y `docker-compose.yml` | Los flujos los leen como variables de entorno (`$env.TELEGRAM_CHAT_ID`) |
| Cuenta de la API | `n8n@demo.pe` / `solo-lectura-2026`, rol Consulta | La demo la crea al arrancar. Puede leer el panel y los comprobantes; si alguien se la lleva, no sirve para emitir |
| Las filas para Power BI | `n8n/datos/ventas_diarias.csv` | Carpeta compartida con el contenedor; git la ignora |

La cuenta del editor, la clave de cifrado de n8n y la cuenta de la API son solo para probar en tu máquina, como las de la API. En un servidor define `N8N_ENCRYPTION_KEY`, `FACTURACION_CORREO` y `FACTURACION_CLAVE`, y cambia la cuenta del editor.

**Power BI.** En **Obtener datos > Texto/CSV**, elige `n8n/datos/ventas_diarias.csv`. La fecha va como `AAAA-MM-DD` y los montos con punto decimal; si tu Windows usa coma decimal y Power BI lee mal los montos, en **Transformar datos** cambia el tipo de esas columnas con **Usar configuración regional > Inglés (Estados Unidos)**. Con **Actualizar** toma las filas nuevas.

## Endpoints

| Método | Ruta | Qué hace |
|---|---|---|
| `POST` | `/api/comprobantes` | Emite una factura o boleta |
| `GET` | `/api/comprobantes` | Lista los comprobantes, del más reciente al más antiguo (`?estado=Pendiente`) |
| `GET` | `/api/comprobantes/{id}` | Detalle con líneas, montos, hash de la firma, respuesta de SUNAT, notas vinculadas y comunicaciones de baja |
| `GET` | `/api/comprobantes/{id}/xml` | XML firmado, con el nombre que exige SUNAT (`RUC-01-F001-1.xml`) |
| `GET` | `/api/comprobantes/{id}/pdf` | Representación impresa con código QR (se abre en el navegador) |
| `POST` | `/api/comprobantes/{id}/notas-credito` | Emite una nota de crédito sobre una factura o boleta aceptada |
| `POST` | `/api/comprobantes/{id}/notas-debito` | Emite una nota de débito sobre una factura o boleta aceptada |
| `POST` | `/api/comprobantes/{id}/baja` | Da de baja un comprobante aceptado (RA para facturas, RC para boletas) y devuelve el resultado o el ticket |
| `POST` | `/api/bajas/{id}/procesar` | Envía la comunicación pendiente o consulta su ticket (`getStatus`) |
| `GET` | `/api/bajas/{id}`, `/api/bajas/{id}/xml`, `/api/bajas/{id}/cdr` | Detalle, XML firmado y constancia de una baja |
| `PUT` | `/api/emisor/envio-boletas` | Elige si las boletas van una por una o en el resumen diario (solo administradores) |
| `GET` | `/api/resumenes/por-informar` | Boletas y notas por informar, agrupadas por fecha de emisión, con su plazo |
| `POST` | `/api/resumenes` | Informa ahora las boletas de una fecha en un resumen diario (estado 1) |
| `GET` | `/api/resumenes`, `/api/resumenes/{id}` | Resúmenes enviados y el detalle de uno, con sus comprobantes |
| `POST` | `/api/resumenes/{id}/procesar` | Envía el resumen pendiente o consulta su ticket |
| `GET` | `/api/resumenes/{id}/xml`, `/api/resumenes/{id}/cdr` | XML firmado y constancia de un resumen |
| `POST` | `/api/comprobantes/{id}/enviar` | Envía a SUNAT ahora, sin esperar al envío automático |
| `POST` | `/api/comprobantes/{id}/consultar-cdr` | Pregunta a SUNAT por el CDR de una factura (o su nota) en Error (`getStatusCdr`) |
| `GET` | `/api/comprobantes/{id}/cdr` | Constancia de recepción de SUNAT (`R-RUC-01-F001-1.zip`) |
| `GET`, `POST` | `/api/clientes`, `/api/productos` | Catálogos |
| `GET` | `/api/series`, `/api/emisor` | Configuración del emisor |
| `PUT` | `/api/emisor/cuenta-detracciones` | Registra o quita la cuenta de detracciones del Banco de la Nación (solo administradores) |
| `GET` | `/api/detracciones` | Servicios sujetos a detracción con su porcentaje |
| `GET` | `/api/tipo-cambio` | Tipo de cambio que rige hoy (o en la `fecha` indicada), con su origen: SUNAT o registrado a mano |
| `PUT` | `/api/tipo-cambio` | Registra el tipo de cambio compra y venta de un día (solo administradores) |
| `POST` | `/api/comprobantes/{id}/cuotas/{numero}/cobro` | Registra el cobro de una cuota del cronograma vigente (hoy, o la `fecha` indicada). `id` es la factura o la nota de ajuste que fijó la cuota |
| `DELETE` | `/api/comprobantes/{id}/cuotas/{numero}/cobro` | Deshace el cobro de una cuota |
| `GET` | `/api/panel` | Ventas de hoy y del mes por moneda (con su IGV) y en soles, ventas de los últimos 30 días, lo que necesita atención y lo que falta cobrar |
| `POST` | `/api/auth/ingresar` | Inicia sesión y devuelve el token (`Authorization: Bearer ...`) |
| `GET` | `/api/auth/yo` | Usuario de la sesión |
| `POST` | `/api/auth/clave` | Cambia la contraseña propia y devuelve un token nuevo |
| `GET`, `POST` | `/api/usuarios` | Lista y crea usuarios (solo administradores) |
| `PUT` | `/api/usuarios/{id}/estado` | Activa o desactiva una cuenta (solo administradores) |

Ejemplo:

```json
POST /api/comprobantes
{
  "serie": "F001",
  "clienteId": 1,
  "items": [{ "productoId": 1, "cantidad": 2 }]
}
```

```json
POST /api/comprobantes/5/notas-credito
{
  "motivo": "DevolucionPorItem",
  "sustento": "El cliente devolvió un café",
  "items": [{ "orden": 1, "cantidad": 1 }]
}
```

```json
POST /api/comprobantes/5/notas-debito
{
  "motivo": "InteresesMora",
  "sustento": "Pago con 10 días de atraso",
  "conceptos": [
    { "descripcion": "Intereses moratorios", "cantidad": 1, "valorUnitario": 4.5, "afectacion": "Inafecto" },
    { "descripcion": "Gastos de cobranza", "cantidad": 1, "valorUnitario": 10, "afectacion": "Gravado" }
  ]
}
```

## Hoja de ruta

- [x] **Etapa 1: emisión.** Dominio, cálculo de IGV, correlativos concurrentes, XML UBL 2.1, firma digital, API, pruebas, Docker y CI.
- [x] **Etapa 2: SUNAT.** ZIP, envío por `sendBill`, lectura del CDR, estados Aceptado / Rechazado / Error y reintentos en segundo plano. Probado contra el servicio beta.
- [x] **Etapa 3: representación impresa.** PDF A4 con código QR y valor resumen.
- [x] **Etapa 4: interfaz web.** Next.js 16: lista con filtro por estado, emisión con totales en vivo, detalle con respuesta de SUNAT y envío manual, descarga de PDF, XML y CDR, clientes y productos.
- [x] **Etapa 5: inicio de sesión.** Usuarios con roles, contraseñas con hash, bloqueo por intentos, tokens que se invalidan al cambiar la contraseña o desactivar la cuenta, y nueva identidad visual de la web.
- [x] **Etapa 6: pruebas de integración.** API real sobre PostgreSQL en Docker con Testcontainers: sesiones y permisos, emisión concurrente, reglas de negocio y envío a SUNAT con un cliente falso.
- [x] **Etapa 7: consulta de CDR.** `getStatusCdr` para resolver facturas en Error, con verificación de que el CDR sea del mismo número.
- [x] **Etapa 8: notas de crédito.** Anulación y devolución total o por ítem, con saldo por línea, series FC01 y BC01, XML `CreditNote`, PDF y pantalla para emitirlas desde el comprobante. Probado contra el servicio beta.
- [x] **Etapa 9: notas de débito.** Intereses por mora, aumento en el valor y penalidades, con conceptos gravados o inafectos, series FD01 y BD01, XML `DebitNote`, PDF y pantalla para emitirlas. Probado contra el servicio beta.
- [x] **Etapa 10: comunicación de baja.** Baja de facturas y sus notas con `sendSummary` y `getStatus`, correlativo diario, consulta del ticket en segundo plano, sello de baja en la web y en el PDF. Probado contra el servicio beta.
- [x] **Etapa 11: resumen diario para anular boletas.** Boletas y sus notas se dan de baja con un resumen diario en estado 3, con su propio correlativo diario RC. Probado contra el servicio beta.
- [x] **Etapa 12: descuentos por nota de crédito.** Motivos 04 (descuento global) y 05 (descuento por ítem) sobre facturas, con tope en el saldo del comprobante y de cada línea. Probado contra el servicio beta.
- [x] **Etapa 13: ventas en dólares.** Productos en soles o en dólares; el comprobante, sus notas y sus bajas van en la moneda de sus productos. Probado contra el servicio beta.
- [x] **Etapa 14: operaciones exoneradas e inafectas.** Productos gravados, exonerados o inafectos; comprobantes mixtos con un subtotal por tributo en el XML; notas, bajas y PDF con cada operación aparte. Probado contra el servicio beta.
- [x] **Etapa 15: boletas por resumen diario.** Ajuste de la empresa para informar boletas y sus notas en un resumen diario (estado 1), con envío automático desde el día siguiente y botón para enviar el de hoy. Probado contra el servicio beta.
- [x] **Etapa 16: panel de inicio y demo.** Portada con el cuadre del día y del mes, gráfico de ventas de 30 días y lo que falta atender; lista de comprobantes adaptada al teléfono; demo con Docker en un comando, con una semana de ventas aceptadas por el servicio beta.
- [x] **Etapa 17: detracciones.** Facturas por servicios del Anexo 3 del SPOT, con tipo de operación 1001, leyenda, cuenta del Banco de la Nación, porcentaje y monto en el XML, el PDF y la web; cuenta de la empresa en la nueva pantalla Empresa. Probado contra el servicio beta.
- [x] **Etapa 18: ventas al crédito.** Facturas en cuotas con monto y vencimiento en el XML, el PDF y la web; registro de cobros por cuota y sección Por cobrar en el panel. Probado contra el servicio beta.
- [x] **Etapa 19: notas de crédito sobre ventas al crédito.** Las notas rebajan lo que falta cobrar y la nota de ajuste (motivo 13) cambia montos y fechas de las cuotas, con importes en cero. Probado contra el servicio beta.
- [x] **Etapa 20: tipo de cambio.** El tipo de cambio venta del día, consultado a SUNAT o registrado a mano, queda en cada venta en dólares: habilita boletas en dólares sin documento y detracciones en dólares, y el panel suma en soles. Probado contra el servicio beta.
- [x] **Etapa 21: operaciones gratuitas.** Productos de regalo (bonificaciones) con su valor referencial, fuera del total, en facturas, boletas, notas y el resumen diario. Probado contra el servicio beta.
- [x] **Etapa 22: automatización con n8n.** Resumen diario de ventas y alerta de pendientes por Telegram, con una fila por día en un CSV para Power BI, sobre una cuenta nueva de solo consulta. n8n se suma a la demo con su propio perfil de Docker.
- [ ] **Ideas para seguir:** detracciones por venta de bienes, exportaciones e IVAP.

Alcance actual: ventas internas gravadas, exoneradas o inafectas, en soles o dólares, con bonificaciones gratuitas. Quedan fuera, por ahora, los retiros gratuitos distintos de la bonificación (premios, donaciones, publicidad), las exportaciones, el IVAP, los descuentos, las notas de crédito por corrección, bonificación o ajuste (motivos 03, 08, 09 y 10), los descuentos por nota sobre boletas, la modificación de boletas ya informadas por resumen (estado 2) y monedas distintas de soles y dólares.

## Notas sobre SUNAT

- Los datos de prueba son ficticios: el RUC `20000000001` no pertenece a ninguna empresa.
- Sin certificado configurado, la API firma con un certificado autofirmado de prueba. En producción SUNAT exige un certificado digital emitido por una entidad acreditada; se configura con `Certificado:Ruta` y `Certificado:Clave`.
- La estructura del XML sigue la [guía de factura UBL 2.1 de SUNAT](https://cpe.sunat.gob.pe/sites/default/files/inline-files/guia%2Bxml%2Bfactura%2Bversion%202-1%2B1%2B0%20%282%29_0%20%282%29.pdf). El servicio beta acepta las facturas y boletas generadas, firmadas con RSA-SHA256, con código 0 y sin observaciones.
- El código QR contiene, separados por `|`: RUC del emisor, tipo, serie, número, IGV, total, fecha de emisión, tipo y número de documento del cliente y el valor resumen.
- El PDF usa [QuestPDF](https://www.questpdf.com/) con su licencia Community, gratuita para empresas con ingresos anuales menores a USD 1 millón. Una empresa más grande necesita una licencia comercial.
- El servicio beta no valida la clave SOL ni el certificado: aceptar ahí no garantiza que producción acepte. Antes de pasar a producción hay que probar con el certificado y el usuario SOL reales de la empresa.

## Tecnologías

.NET 10 · ASP.NET Core Minimal APIs · Entity Framework Core · PostgreSQL · System.Security.Cryptography.Xml · QuestPDF · QRCoder · xUnit · Next.js 16 · React 19 · Tailwind CSS 4 · Docker · GitHub Actions
