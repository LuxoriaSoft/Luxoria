# LuxStudio messaging (RabbitMQ)

LuxAPI uses RabbitMQ to run slow or side-effect work outside the HTTP request: emails, real-time notifications, photo post-processing and scheduled cleanup.

Code: `LuxStudio/LuxAPI/LuxAPI/Services/Messaging/` and `Models/Messaging/Messages.cs`.

## Topology

One durable topic exchange, `lux.events`. Each queue has a dead-letter queue (`<queue>.dlq`) bound to `lux.dlx`.

| Queue | Routing key | Message | Consumer | Effect |
|---|---|---|---|---|
| `lux.email` | `email.*` (published as `email.send`) | `EmailMessage` | `EmailConsumer` | Sends the email through `EmailService` (SMTP) |
| `lux.notification` | `notify.*` (published as `notify.collection`) | `NotificationMessage` | `NotificationConsumer` | Pushes a SignalR event to the collection group on `/hubs/chat` |
| `lux.photo.process` | `photo.uploaded` | `PhotoUploadedMessage` | `PhotoProcessingConsumer` | Checks the object exists in MinIO, then sends `PhotoProcessed` to the collection group |
| `lux.maintenance` | `maintenance.cleanup` | `CleanupMessage` | `MaintenanceConsumer` | Deletes expired `PendingRegistrations` |

`CleanupScheduler` publishes a cleanup message every 5 minutes.

## Producers

- Emails: controllers inject `IEmailQueue`, which has the same methods as `EmailService` but publishes instead of sending. Used by `AuthController` (forgot password, verification code), `AdminController` (invite) and `CollectionController` (mention, access granted, invitation).
- Chat: `POST api/collection/{id}/chat` publishes `ReceiveMessage` (sender, message, avatar, sentAt, photoId).
- Upload: `POST api/collection/{id}/upload` publishes `photo.uploaded` after the photo row is saved.

## Delivery and failures

- Messages are persistent, published with publisher confirms; consumers use manual acks, prefetch 10.
- On failure a message is re-published with an incremented `x-attempt` header (delay of 2, 4, 8... seconds, capped at 30). After `MaxAttempts` it is rejected to the dead-letter queue. Inspect and replay from the management UI.
- Delivery is at-least-once: handlers must tolerate duplicates (a retried email can be sent twice if the failure happened after the SMTP send).
- If the broker is unreachable, publishing throws. For emails only, `RabbitMQ__FallbackInline=true` sends them directly instead.
- Consumers retry connecting every 5 seconds, so the API can start before the broker.
- `GET /health` reports the broker status.

## Configuration

Required (the API refuses to start without Host, Username and Password):

| Key (env var) | Default | Notes |
|---|---|---|
| `RabbitMQ:Host` (`RabbitMQ__Host`) | none | |
| `RabbitMQ:Port` | `5672` | |
| `RabbitMQ:Username` | none | |
| `RabbitMQ:Password` | none | |
| `RabbitMQ:VHost` | `/` | |
| `RabbitMQ:FallbackInline` | `false` | Send emails directly when the broker is down |
| `RabbitMQ:MaxAttempts` | `5` | Attempts before dead-lettering |

`appsettings.json` ships with `guest`/`guest` on `localhost` for local development.

## Running it

- Docker Compose (`LuxStudio/docker-compose.yml`): the `rabbitmq` service starts with the stack. Management UI at http://localhost:15672 (default `lux` / `luxpassword`, change them outside local use).
- Kubernetes (`LuxStudio/depl`): `deployment-rabbitmq.yaml` and a `rabbitmq` service in the base. Create the secret first with `luxapi-secrets.sh` in the overlay (`rabbitmq-secret`: `RABBITMQ_DEFAULT_USER`, `RABBITMQ_DEFAULT_PASS`). Storage is an `emptyDir`, so queued messages are lost if the pod is rescheduled; use a PVC if that matters.

## Adding a new job

1. Add a message record in `Models/Messaging/Messages.cs`.
2. Add a queue and binding in `Topology` (`RabbitMqOptions.cs`); the queue and its DLQ are declared automatically.
3. Subclass `RabbitMqConsumerBase<T>` (see `Consumers.cs`) and register it with `AddHostedService` in `Program.cs`.
4. Publish with `IMessagePublisher.PublishAsync(routingKey, message)`.
