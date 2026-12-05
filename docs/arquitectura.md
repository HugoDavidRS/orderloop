# Decisiones de arquitectura

## Coreografía en lugar de orquestador

La saga tiene tres pasos y una sola compensación (liberar la reserva si el cobro falla). Con
coreografía cada servicio reacciona a eventos y no hay un componente central que mantener. El
costo es que el flujo no está escrito en un solo lugar; lo compensan el diagrama del README, las
pruebas de `OrderSagaTests` y la traza distribuida, que muestra el flujo real de cada pedido.
Si la saga creciera (envíos, devoluciones, timeouts), convendría un orquestador con estado
persistido.

## Una base de datos por servicio

Cada servicio tiene su propia base (`orders`, `inventory`, `payments`) en el mismo servidor de
PostgreSQL para que el entorno local sea ligero. Ningún servicio lee tablas de otro; lo único
compartido son los contratos de `OrderLoop.Contracts`. Separarlos en servidores distintos es
solo cambiar cadenas de conexión.

## Por qué outbox e inbox propios y no MassTransit o Wolverine

Ambas bibliotecas resuelven esto y en un equipo serían la opción razonable. Aquí la meta era
mostrar el mecanismo: `OrderLoop.Messaging` son unos cientos de líneas con pruebas que cubren
cada garantía. Las decisiones principales:

| Decisión | Motivo |
|---|---|
| El outbox se escribe con el mismo `DbContext` | La atomicidad la da la transacción de EF Core, sin coordinador externo. |
| `FOR UPDATE SKIP LOCKED` al leer el outbox | Varias réplicas pueden despachar sin publicar dos veces la misma fila. |
| Confirmaciones del broker y `mandatory=true` | Una fila solo se marca publicada si RabbitMQ la aceptó en alguna cola. |
| El lote se corta en el primer error | Evita adelantar eventos posteriores de un mismo agregado. |
| Inbox con llave `(MessageId, Handler)` | Un evento con dos manejadores en el mismo servicio se deduplica por manejador. |
| El manejador no llama a `SaveChanges` | El consumidor guarda cambios, inbox y outbox en una sola transacción. |
| Conflicto de concurrencia: reintento inmediato | Es transitorio y se resuelve releyendo; pasar por la cola solo agregaría espera. |
| Reintentos republicando con `x-attempt` | Permite espera exponencial sin plugins del broker y deja el conteo visible. |
| Colas quorum | Replicadas y con garantías de entrega más fuertes que las clásicas en un clúster. |

## Orden de los eventos

RabbitMQ conserva el orden dentro de una cola, pero un reintento lo puede alterar: por ejemplo,
`payments.captured` puede llegar a pedidos antes que `inventory.reserved`. Por eso el agregado
`Order` acepta `Confirm` desde `Pending` y cada transición devuelve `false` (en lugar de lanzar
excepción) cuando el evento ya no aplica. Un evento tardío se registra y se ignora.

## Trazas

El contexto de traza se guarda al encolar el evento, no al publicarlo, porque la publicación
ocurre después en un `BackgroundService` sin contexto. El span de publicación continúa ese
contexto y su propio id viaja en los encabezados AMQP para que el consumidor cuelgue de él. Un
sampler descarta los spans de cliente sin padre (el sondeo del outbox cada 500 ms y los health
checks generan miles por hora y no aportan).
