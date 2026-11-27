# orderloop

[![CI](https://github.com/HugoDavidRS/orderloop/actions/workflows/ci.yml/badge.svg)](https://github.com/HugoDavidRS/orderloop/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL 17](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![RabbitMQ 4](https://img.shields.io/badge/RabbitMQ-4-FF6600?logo=rabbitmq&logoColor=white)
![OpenTelemetry](https://img.shields.io/badge/OpenTelemetry-trazas%20y%20m%C3%A9tricas-425CC7?logo=opentelemetry&logoColor=white)
[![Licencia MIT](https://img.shields.io/badge/licencia-MIT-blue)](LICENSE)

Sistema de pedidos hecho con **tres microservicios en .NET 10** (pedidos, inventario y pagos) que
se coordinan por eventos en RabbitMQ. Cada servicio tiene su propia base de datos PostgreSQL y
ninguno llama a otro por HTTP: un pedido se confirma o se rechaza a través de una saga
coreografiada, con compensación cuando el cobro falla.

Lo interesante no es el dominio sino las garantías: **ningún evento se pierde aunque RabbitMQ
esté caído, ningún mensaje se aplica dos veces aunque llegue repetido, nunca se vende más de lo
que hay en inventario, y cada pedido se puede seguir de punta a punta en una sola traza**.

![Traza de un pedido que cruza los tres servicios en Aspire Dashboard](docs/img/traza.png)

## Cómo funciona

```mermaid
sequenceDiagram
    autonumber
    actor Cliente
    participant P as Pedidos
    participant I as Inventario
    participant G as Pagos
    Cliente->>P: POST /orders
    P-->>Cliente: 202 Accepted (Pending)
    P->>I: orders.placed
    alt hay existencias
        I->>P: inventory.reserved
        I->>G: inventory.reserved
        alt cobro aprobado
            G->>P: payments.captured  (Confirmed)
            G->>I: payments.captured  (la reserva se vuelve definitiva)
        else cobro rechazado
            G->>P: payments.declined  (Rejected)
            G->>I: payments.declined  (se libera lo apartado)
        end
    else faltan existencias
        I->>P: inventory.rejected  (Rejected, con el detalle de lo que faltó)
    end
```

Todas las flechas entre servicios son mensajes en el exchange `orderloop.events` (tipo topic).
Cada servicio tiene su cola durable (quorum) y su cola de dead letters `.dlq`.

| Servicio | Responsable de | Publica | Consume |
|---|---|---|---|
| **Pedidos** (`:8081`) | API pública, catálogo y estado del pedido | `orders.placed` | `inventory.*`, `payments.*` |
| **Inventario** (`:8082`) | Existencias y reservas por pedido | `inventory.reserved`, `inventory.rejected` | `orders.placed`, `payments.*` |
| **Pagos** (`:8083`) | Cobro con una pasarela simulada | `payments.captured`, `payments.declined` | `inventory.reserved` |

## Las garantías y cómo se logran

### 1. Outbox transaccional: no hay pedido sin evento

Guardar el pedido y luego publicar en RabbitMQ son dos sistemas distintos; si el proceso cae
entre ambos pasos, el pedido existe pero nadie se entera. Aquí el evento se escribe en la tabla
`outbox_messages` **en la misma transacción** que el pedido, y un `BackgroundService` lo
publica después:

```csharp
db.Orders.Add(order);
outbox.Enqueue(new OrderPlaced(...));   // misma transacción
await db.SaveChangesAsync(ct);
```

El despachador lee con `FOR UPDATE SKIP LOCKED`, así que varias réplicas pueden despachar a la
vez sin publicar dos veces la misma fila, y publica con **confirmaciones del broker** y
`mandatory=true`: si RabbitMQ no confirma o no hay cola que reciba el mensaje, la fila se queda
pendiente y se reintenta. La prueba `Sin_cola_destino_el_evento_espera_en_el_outbox` lo
comprueba.

### 2. Inbox idempotente: un mensaje repetido no tiene efecto

La entrega de RabbitMQ es *al menos una vez*. Cada manejador corre en una transacción que
también inserta `(MessageId, Handler)` en `inbox_messages`; si esa llave ya existe, el mensaje
se descarta. Como el registro del inbox y el cambio de negocio se guardan juntos, no hay ventana
en la que uno quede sin el otro.

### 3. Sin sobreventa

Inventario aparta **todas las líneas o ninguna**. `stock_items` usa `xmin` de PostgreSQL como
token de concurrencia optimista: si dos pedidos compiten por las últimas unidades, el segundo
en guardar recibe un conflicto, el consumidor repite de inmediato con datos frescos y ve que ya
no alcanza. La prueba `Pedidos_simultaneos_no_venden_mas_de_lo_que_hay` manda 8 pedidos al mismo
tiempo por 3 laptops y verifica que se confirman exactamente 3. Además hay un `CHECK
(available >= 0)` en la tabla como última defensa.

### 4. Reintentos con espera y dead letters

Un error en un manejador se reintenta con espera exponencial (200 ms, 400 ms, 800 ms...). Al
agotar `MaxAttempts` el mensaje va a la cola `.dlq` con el último error en el encabezado
`x-last-error`. Un JSON inválido o un tipo desconocido va directo a dead letters, sin reintentos
que no servirían de nada.

### 5. Idempotencia también en la API y en el cobro

- `POST /orders` acepta el encabezado `Idempotency-Key`. Repetir la petición devuelve el pedido
  original con `200`. La carrera de 8 peticiones simultáneas con la misma llave la resuelve el
  índice único de PostgreSQL, no un candado en memoria.
- Pagos manda el `OrderId` como llave de idempotencia a la pasarela, como se hace con pasarelas
  reales, para que un reintento después de cobrar no cobre otra vez.

### 6. Una traza por pedido

El contexto de traza (`traceparent`) se guarda en el outbox junto con el evento y viaja en los
encabezados AMQP. El span de publicación cuelga de la petición HTTP y el de proceso cuelga de la
publicación, así que el pedido completo aparece como una sola traza con los tres servicios,
incluidas las consultas a PostgreSQL de cada salto (imagen de arriba). Cuando el cobro se
rechaza, la compensación en inventario aparece en la misma traza:

![Traza de un pedido con pago rechazado y compensación en inventario](docs/img/traza-compensacion.png)

Métricas propias, además de las de ASP.NET Core, HttpClient y el runtime:

| Métrica | Qué mide |
|---|---|
| `orderloop.orders.placed` | Pedidos registrados |
| `orderloop.orders.completed` | Pedidos terminados, por estado (`Confirmed`, `Rejected`) |
| `orderloop.orders.time_to_final` | Tiempo desde el registro hasta el estado final |
| `orderloop.messaging.published` | Mensajes publicados desde el outbox, por tipo |
| `orderloop.messaging.consumed` | Mensajes recibidos por resultado: `processed`, `duplicate`, `retried`, `dead_lettered` |
| `orderloop.outbox.delay` | Tiempo entre que ocurre el evento y llega al broker |
| `orderloop.messaging.process.duration` | Duración del manejo de un mensaje con su transacción |

## Ejecutarlo

Requisito: Docker Desktop.

```powershell
git clone https://github.com/HugoDavidRS/orderloop.git
cd orderloop
docker compose up --build
```

| Qué | Dónde |
|---|---|
| API de pedidos (Scalar) | http://localhost:8081/scalar |
| API de inventario | http://localhost:8082/scalar |
| API de pagos | http://localhost:8083/scalar |
| Trazas, métricas y logs (Aspire Dashboard) | http://localhost:18888 |
| Consola de RabbitMQ (`orderloop` / `orderloop`) | http://localhost:15672 |

Con todo arriba, `scripts/demo.ps1` manda pedidos de ejemplo, incluidos casos de tarjeta
bloqueada, falta de existencias y monto sobre el límite:

![Salida de scripts/demo.ps1](docs/img/demo.png)

También hay peticiones listas en [`requests.http`](requests.http). Reglas de la pasarela
simulada: los clientes cuyo id empieza con `bloqueado` tienen la tarjeta rechazada y los montos
mayores a 30 000 MXN se rechazan por fondos.

![Colas en RabbitMQ: una por servicio con su cola de dead letters](docs/img/rabbitmq.png)

## Pruebas

```powershell
dotnet test
```

**78 pruebas**: 56 unitarias (dominio, validación, serialización de eventos, reintentos,
pasarela, sampler de trazas) y 22 de integración que levantan **PostgreSQL y RabbitMQ reales con
Testcontainers** (por eso necesitan Docker). Las de integración arrancan los tres servicios en el
mismo proceso, cada uno con su base de datos y un exchange propio de la prueba, y recorren la
saga completa: confirmación, falta de existencias, pago rechazado con liberación de la reserva,
pedidos simultáneos, mensajes duplicados, JSON inválido, reintentos hasta dead letters y la
propagación de la traza.

![Salida de dotnet test](docs/img/pruebas.png)

CI (GitHub Actions) revisa formato, corre las unitarias en Linux y Windows, las de integración en
Linux y una prueba de humo contra `docker compose`.

## Estructura

```
src/
  BuildingBlocks/
    OrderLoop.Contracts/        eventos de integración (el contrato entre servicios)
    OrderLoop.Messaging/        outbox, inbox, publicador y consumidor de RabbitMQ, telemetría
    OrderLoop.ServiceDefaults/  EF Core, OpenTelemetry, health checks y OpenAPI comunes
  Orders/OrderLoop.Orders.Api/
  Inventory/OrderLoop.Inventory.Api/
  Payments/OrderLoop.Payments.Api/
tests/
  OrderLoop.UnitTests/
  OrderLoop.IntegrationTests/   Testcontainers: PostgreSQL 17 y RabbitMQ 4
deploy/postgres/init.sql        una base de datos por servicio
docker-compose.yml
```

Más detalle de las decisiones en [docs/arquitectura.md](docs/arquitectura.md).

## Límites conocidos

- La latencia de punta a punta (unos 0.7 s en la traza de arriba) la domina el sondeo del outbox
  cada 500 ms en cada salto. Se puede bajar con `LISTEN/NOTIFY` de PostgreSQL; está en los issues.
- Las filas publicadas del outbox y las del inbox no se purgan todavía.
- La pasarela de pagos es simulada; la interfaz `IPaymentGateway` es el punto para conectar una
  real.

## Licencia

[MIT](LICENSE) © 2026 Hugo David Rosas Labra
