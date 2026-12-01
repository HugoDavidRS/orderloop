# Cambios

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y versiones según
[SemVer](https://semver.org/lang/es/).

## [1.0.1] - 2026-12-01

### Corregido
- El apagado de un servicio podía quedarse hasta 20 s esperando a que RabbitMQ confirmara el
  cierre del canal, y en las pruebas de integración eso aparecía como un fallo intermitente por
  tiempo agotado. Ahora el cierre de canales y conexiones tiene un límite de 3 s y, si se agota,
  se aborta.

## [1.0.0] - 2026-11-28

### Agregado
- README con diagrama de la saga, capturas de trazas y de RabbitMQ, y documento de decisiones de
  arquitectura.
- Flujo de release que publica las imágenes de los tres servicios en GitHub Container Registry.

## [0.4.0] - 2026-11-26

### Agregado
- OpenTelemetry en los tres servicios: trazas, métricas y logs exportados por OTLP.
- Propagación del contexto de traza por encabezados AMQP: un pedido es una sola traza.
- Métricas de negocio y de mensajería.
- Dockerfile y docker compose con PostgreSQL, RabbitMQ y Aspire Dashboard; prueba de humo en CI.

### Cambiado
- Un conflicto de concurrencia optimista se reintenta de inmediato en el consumidor.

## [0.3.0] - 2026-11-24

### Agregado
- Servicio de inventario con reservas todo o nada y compensación al rechazarse el cobro.
- Servicio de pagos con pasarela simulada e idempotente por pedido.
- Pruebas de punta a punta de la saga con Testcontainers.

## [0.2.0] - 2026-11-21

### Agregado
- Contratos de eventos, outbox transaccional, inbox idempotente, reintentos y dead letters.
- Pedidos publica `orders.placed` y reacciona a los eventos de inventario y pagos.

## [0.1.0] - 2026-11-18

### Agregado
- API de pedidos con EF Core y PostgreSQL, catálogo e `Idempotency-Key`.
- CI con formato, pruebas unitarias en Linux y Windows e integración con Testcontainers.

[1.0.1]: https://github.com/HugoDavidRS/orderloop/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/HugoDavidRS/orderloop/compare/v0.4.0...v1.0.0
[0.4.0]: https://github.com/HugoDavidRS/orderloop/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/HugoDavidRS/orderloop/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/HugoDavidRS/orderloop/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/HugoDavidRS/orderloop/releases/tag/v0.1.0
