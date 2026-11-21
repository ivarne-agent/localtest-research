# Notifications: production analysis

Research date: 2026-10-20 (task 6 of [`../../TODO.md`](../../TODO.md)), for vendoring production Notifications; the
component as built is [`../../localtest/components/notifications/`](../../localtest/components/notifications/README.md),
its upstream items are in [`../../localtest/upstreaming/notifications.md`](../../localtest/upstreaming/notifications.md).

## Summary

- **The question in TODO.md rests on a stale premise: there is no Kafka.** The pinned `altinn-notifications` has no
  occurrence of "kafka" in any file (`grep -rIil kafka .` is empty). Queues are **Azure Service Bus through Wolverine**,
  and the only place the API host touches it is one registration call
  ([`Program.cs:226`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Program.cs#L226)) and three publisher classes that all go through one small
  interface, `IMessageBusPublisher`. The old `altinn-notifications-email` and `-sms` repositories are archived (both
  2026-03-02, `gh api repos/Altinn/<repo>`) and now live in the monorepo as `components/email-service` and
  `components/sms-service`; they are separate hosts that sit behind the queue and are **not needed by the orders API
  locally**.

## 1. Pins

| Repo | Commit | What was read |
| --- | --- | --- |
| [`Altinn/altinn-notifications`](https://github.com/Altinn/altinn-notifications/tree/a4aa959a5c50094048aceb98af8dccd9db17fca8) | `a4aa959` (= `origin/main`, 2026-10-20; the clone is shallow, so history before 2026-10-16 was not read) | `components/api`, `components/shared`, the Email and SMS hosts' queue handlers and mocks, `docs/architecture`, `Dockerfile`, build files, CI |
| [`Altinn/app-lib-dotnet`](https://github.com/Altinn/app-lib-dotnet/tree/f70859365a3ce4e8a1eda393321ddf67473a755c) | `f708593` (= `origin/main`, 2026-10-20; the local checkout is at `4740bb2`, files read with `git show` at the pin) | the five notification clients, `NotificationService`, the callback controller, DI |
| [`Altinn/altinn-correspondence`](https://github.com/Altinn/altinn-correspondence/tree/6dcf561945f73e8f28f0a95747ee4fafa012aa89) | `6dcf561` (= `origin/main`, 2026-10-16) | `AltinnNotificationService`, `AltinnDevNotificationService`, DI |
| [`Altinn/altinn-auth`](https://github.com/Altinn/altinn-auth/tree/3d51810374b255aeaa179993e53864d122586a65) | `3d51810` (= `origin/main`, 2026-10-19; the pin of the vendored Authentication) | Authentication's `AltinnNotificationClient`, Access Management's notification outbox and client |
| [`Altinn/altinn-profile`](https://github.com/Altinn/altinn-profile/tree/d1f9871c40bf00eda949338957ce4259e4ae5a24) | `d1f9871` (= `origin/main`, 2026-10-19) | the four contact-point controllers Notifications calls |
| [`Altinn/altinn-studio`](https://github.com/Altinn/altinn-studio/tree/447e53eb9797d4fffe63d0c61d05a1f692b4ec48) | `447e53e` (2026-10-16) | the old localtest's Notifications copy (reference only) |
| `Altinn/dialogporten`, `Altinn/altinn-dialogporten-adapter` | `0946da8`, `0a32985` | grepped for calls to Notifications: none (Dialogporten has the condition-check scope for Notifications' *incoming* call, see 2.5) |

This repository: the worktree is on `origin/main` at `5449dfc`.

## 2. The consumer contract

All paths are under `notifications/api/v1/` on the platform origin (`http://local.altinn.cloud:8000/` locally).

### 2.1 Authentication of the API

The orders API accepts either of two credentials on every `[Authorize(Policy = CreateScopeOrPlatformAccess)]` action:
a **platform access token** in the `PlatformAccessToken` header, or a bearer token with the scope
`altinn:serviceowner/notifications.create`
([policy](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Program.cs#L300-L304),
[`CreateScopeOrAccessTokenRequirement.cs:12-16`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Authorization/CreateScopeOrAccessTokenRequirement.cs#L12-L16),
[`AuthorizationConstants.cs:16`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Configuration/AuthorizationConstants.cs#L16)). `ApprovedIssuers` is empty, which I read as "any
issuer whose signature validates" (the handler is in `Altinn.Common.AccessToken`, not read). The order's creator (`creator` in every response, used to
scope reads) is the **issuer of the platform token**, which is the organisation for an app (`ttd`) and `platform` for
Authentication, or the `urn:altinn:org` claim of the bearer token
([`OrgExtractorMiddleware.cs:43-60`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Middleware/OrgExtractorMiddleware.cs#L43-L60)). Validation of the platform token
needs the public signing keys, which production reads from Key Vault (`IPublicSigningKeyProvider`,
[`Program.cs:324`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Program.cs#L324)): the shared test certificate fake as in Events. Bearer tokens are
validated against Authentication's OpenID metadata
([`appsettings.json:35-39`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/appsettings.json#L35-L39)).

### 2.2 Endpoints each local consumer calls

| Consumer | Call | Credential | What the consumer does with the answer |
| --- | --- | --- | --- |
| **app-lib** `NotificationOrderClient`, v2 "future" API; ordered from `NotificationService.NotifyInstanceOwnerOnInstantiation` when the instantiation request carries a notification ([`InstancesController.cs:440`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Api/Controllers/InstancesController.cs#L440), [`NotificationService.cs:63-76`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/NotificationService.cs#L63-L76)) | `POST future/orders` ([`NotificationOrderClient.cs:50`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/Future/NotificationOrderClient.cs#L50)). Body `NotificationOrderRequest`: `idempotencyId`, `sendersReference`, `requestedSendTime`, `conditionEndpoint` (the app's own callback, `…/{org}/{app}/api/v1/notification-webhook-listener/{instanceId}?code=…`, [`NotificationService.cs:278-287`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/NotificationService.cs#L278-L287)), `recipient` with exactly one of `recipientOrganization` (line 181), `recipientPerson` (213), `recipientExternalIdentity` (245), plus `reminders[]` | platform access token `GenerateAccessToken(org, app)` ([`NotificationOrderClient.cs:60`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/Future/NotificationOrderClient.cs#L60)) | `201` with `{ notificationOrderId, notification: { shipmentId, sendersReference }, reminders: [...] }`; logs the ids; any non-2xx becomes `NotificationOrderException`, which the instantiation catches and logs |
| app-lib `EmailNotificationClient`, v1 | `POST orders/email` ([`EmailNotificationClient.cs:50`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/Email/EmailNotificationClient.cs#L50)); body `subject`, `body`, `sendersReference`, `recipients[]`, `contentType`, `requestedSendTime` | platform access token | `{ orderId }` returned to the app's own code (the `IEmailNotificationClient` interface is public API for app developers) |
| app-lib `SmsNotificationClient`, v1 | `POST orders/sms` ([`SmsNotificationClient.cs:50`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/Sms/SmsNotificationClient.cs#L50)); body `senderNumber`, `body`, `sendersReference`, `recipients[]`, `requestedSendTime` | platform access token | `{ orderId }` (public API, as above) |
| app-lib `NotificationCancelClient` | `PUT orders/{id}/cancel` ([`NotificationCancelClient.cs:47`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Core/Features/Notifications/Order/NotificationCancelClient.cs#L47)) | platform access token | any non-2xx throws `NotificationCancelException` |
| **Notifications calls the app** (reverse direction) | `GET {conditionEndpoint}`, the app's `NotificationCallbackController` ([`NotificationCallbackController.cs:23`](https://github.com/Altinn/app-lib-dotnet/blob/f70859365a3ce4e8a1eda393321ddf67473a755c/src/Altinn.App.Api/Controllers/NotificationCallbackController.cs#L23), anonymous, validates the `code` query value, answers `{ sendNotification: bool }`; a missing instance cancels the order) | production sends a Maskinporten token (`altinn:system/notifications.condition.check`), the app ignores it | decides at send time whether the order still goes out. The URL host is the app's external base URL, so the Notifications container must reach `local.altinn.cloud:8000` (host gateway, as the Events container does) |
| **Correspondence** `AltinnNotificationService` (task 7), all v1 paths | `POST future/orders` with `NotificationOrderRequestV2` ([`AltinnNotificationService.cs:28`](https://github.com/Altinn/altinn-correspondence/blob/6dcf561945f73e8f28f0a95747ee4fafa012aa89/src/Altinn.Correspondence.Integrations/Altinn/Notifications/AltinnNotificationService.cs#L28)); `PUT orders/{id}/cancel` (:53); `GET orders/{id}/status` (:64) followed by `GET <links.self>` of the e-mail and SMS summaries (:97, :110); `GET future/shipment/{shipmentId}` (:126); `POST future/orders/composed-email` (:145) | Maskinporten bearer, scopes `altinn:serviceowner/notifications.create`, `.read`, `.composedemail.create` ([`appsettings.json:15`](https://github.com/Altinn/altinn-correspondence/blob/6dcf561945f73e8f28f0a95747ee4fafa012aa89/src/Altinn.Correspondence.API/appsettings.json#L15)), via `AddMaskinportenHttpMessageHandler` ([`DependencyInjection.cs:67`](https://github.com/Altinn/altinn-correspondence/blob/6dcf561945f73e8f28f0a95747ee4fafa012aa89/src/Altinn.Correspondence.Integrations/DependencyInjection.cs#L67)) | `CreateNotificationV2` treats `422` as "no notification" and returns null, every other failure throws; it stores `notificationOrderId`/`shipmentId`, schedules a delivery check that reads the shipment status. **`links.self` is followed as an absolute URL**, so the API's `GeneralSettings:BaseUri` must be the origin Correspondence can reach (no trailing slash: [`ResourceLinkExtensions.cs:20-26`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Extensions/ResourceLinkExtensions.cs#L20-L26)). Without a Maskinporten client id Correspondence swaps in `AltinnDevNotificationService`, which fakes every answer ([`DependencyInjection.cs:45-48`](https://github.com/Altinn/altinn-correspondence/blob/6dcf561945f73e8f28f0a95747ee4fafa012aa89/src/Altinn.Correspondence.Integrations/DependencyInjection.cs#L45-L48)) |
| **Authentication** (vendored, in the stack today) `AltinnNotificationClient` | `POST future/orders` with a direct `recipientEmail` (HTML body, `SendingTimePolicy.Anytime`), used by `SelfIdentifiedLinkService` ([`AltinnNotificationClient.cs:25`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication.Integration/Clients/AltinnNotificationClient.cs#L25), [`SelfIdentifiedLinkService.cs:90`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Services/SelfIdentifiedLinkService.cs#L90)) | platform access token `platform`/`authentication` (:86) | `true` on 2xx; failures are logged, the link flow reports "not sent". |
| **Access Management** (vendored; outbox handlers are switched off locally, `Outbox.Handler=false`) | `POST future/orders` through `AltinnNotificationClient.Send` ([`SendNotificationEndpoints.cs:25-26`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/libs/Altinn.Authorization.Integration/src/Altinn.Authorization.Integration.Platform/Notification/SendNotificationEndpoints.cs#L25-L26)); the handlers treat problem code `NOT-00001` ("no contact information") as completed ([`AccessAddedNotificationHandler.cs:66-71`](https://github.com/Altinn/altinn-auth/blob/3d51810374b255aeaa179993e53864d122586a65/src/apps/Altinn.AccessManagement/src/Altinn.AccessMgmt.Core/Outbox/AccessAddedNotificationHandler.cs#L66-L71)) | platform access token | dormant until the outbox is enabled (not planned) |
| Dialogporten, the adapter, Resource Registry, Events, Register | none (grep over each clone at the pins in section 1) | | |
| Profile (not in the stack) | calls Notifications (`NotificationsClient`), irrelevant here | | |

The old localtest in altinn-studio emulates only `POST orders/email` and `POST orders/sms`, copied core code writing
orders to a JSON file; it answers nothing else (no `future/orders`, no status, no cancel)
([`README.md`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/Runtime/localtest/src/Notifications/README.md), reference only).

### 2.3 What the stack therefore needs from the service

1. `future/orders` (all five recipient kinds: e-mail, SMS, person, organisation, external identity; reminders; condition
   endpoint; idempotency), `orders/email`, `orders/sms`, `orders/{id}/cancel`.
2. The read side Correspondence and app developers use: `orders/{id}`, `orders?sendersReference=`, `orders/{id}/status`,
   `orders/{id}/notifications/email|sms`, `future/shipment/{id}`, `future/shipment/feed`, `future/log`.
3. The 422 and `NOT-00001` problem details for unreachable recipients, because two consumers branch on them.
4. Every notification must reach a terminal status without leaving the machine, and be visible to a tester.
5. Recipient resolution for persons, organisations and self-identified users (section 3), which is where a
   stand-alone fake would have the most to invent.

### 2.4 Which orders the seeded test apps place

Of the apps in `altinn-studio/src/test/apps` only `signering-brukerstyrt` mentions notifications (its signee
providers, which go through Correspondence, task 7); none calls the five clients directly (grep). The instantiation
path runs only when a client sends an `InstantiationNotification` with the instance, which the app frontend does not.
So the first consumers in the stack are Authentication's self-identified link e-mail, Correspondence (task 7) and tests
that POST orders as an app. That is also why the inspection side matters more than volume.

### 2.5 The reverse call from Notifications to Dialogporten and to apps

`DialogportenClient.CheckUserAccessToDialog` is only used by the end-user log (`future/enduser/log`) and returns false
when `DialogportenSettings:Enabled` is false ([`DialogportenClient.cs:49-53`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Dialogporten/DialogportenClient.cs#L49-L53));
locally it stays disabled until task 9 and a user-token consumer exist. When an order's `conditionEndpoint` is a
Dialogporten URL, Dialogporten expects a Maskinporten token with `altinn:system/notifications.condition.check`
([`Constants.cs:90`](https://github.com/Altinn/dialogporten/blob/0946da81c676b928db98780afa01fe50943af609/src/Digdir.Domain.Dialogporten.Application/Common/Authorization/Constants.cs#L90)); the shared `IMaskinportenService` fake produces one.

## 3. How production works

```
caller --POST future/orders--> API host (Altinn.Notifications, port 5090)
   |   validate, resolve contact points (Profile, Register, PDP), write the order chain and notifications  [Postgres]
   v
 background loops in the same host (ProcessItemsBackgroundService, plus cron-curl triggers in AKS):
   past-due orders  --> create notifications per recipient (e-mail / SMS rows, status New)
   e-mail loop      --> claim one New notification (FOR UPDATE ... SKIP LOCKED, open transaction) --> publish SendEmailCommand --> commit
   SMS loop (daytime window 09-17 Oslo, or anytime) --> same with SendSmsCommand
   |                                                   |
   v (Azure Service Bus queues, Wolverine)             v
 Email host: ACS send, status check queue          SMS host: Link Mobility
   |  EmailSendResultCommand / delivery report (Event Grid -> queue)   |  SmsSendResultCommand / SmsDeliveryReportCommand
   v                                                                   v
 API host listeners update notification status (Sending, Succeeded, Delivered, Failed_*)  [Postgres]
```

- **Orders API host.** ASP.NET Core, controllers under `notifications/api/v1/…`
  ([`OrdersController.cs:22`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Controllers/OrdersController.cs#L22), `FutureOrdersController` :24,
  `EmailNotificationOrdersController` :20, `SmsNotificationOrdersController` :20, `ShipmentController` :21,
  `StatusFeedController` :21, `NotificationLogController` :24, `TriggerController` :15, plus dashboard, metrics, instant
  orders and the composed e-mail controller). Everything is created by one `WebApplication`.
- **Processing is inside the host, not in a separate worker.** `ProcessItemsBackgroundService` runs six poll loops
  (past-due orders, retry orders, e-mail, composed e-mail, SMS daytime, SMS anytime), each defaulting to **30 tasks and
  a 30 s idle delay** ([`ProcessItemsBackgroundService.cs:36-110`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Core/Services/ProcessItemsBackgroundService.cs#L36-L110),
  [`NotificationConfig.cs:66-125`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Core/Configuration/NotificationConfig.cs#L66-L125)). The `trigger/*` endpoints
  ([`TriggerController.cs:40-147`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications/Controllers/TriggerController.cs#L40-L147)) run one iteration on demand and
  are anonymous; AKS cron jobs also call them
  ([docs](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/docs/architecture/notifications.md#L150-L167)).
- **The queue.** Wolverine with the Azure Service Bus transport. The API publishes `SendEmailCommand`,
  `SendComposedEmailCommand`, `SendSmsCommand` ([`WolverineServiceCollectionExtensions.cs:201-239`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Extensions/WolverineServiceCollectionExtensions.cs#L201-L239))
  and listens on five queues (e-mail and SMS send results, e-mail and SMS delivery reports, e-mail rate limit;
  [`WolverineServiceCollectionExtensions.cs:85-182`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Extensions/WolverineServiceCollectionExtensions.cs#L85-L182)). A
  `PastDueOrdersQueueName` setting exists but nothing reads it in the pinned code (grep). The shared helper turns the
  local-routing convention off, uses `UseAzureServiceBus`, and in development auto-purges queues
  ([`WolverineOptionsExtensions.cs:38-72`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/shared/src/Altinn.Notifications.Shared/Extensions/WolverineOptionsExtensions.cs#L38-L72)). The three
  publishers are thin wrappers around `IMessageBusPublisher.PublishCommandAsync`
  ([`EmailCommandPublisher.cs:12-30`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Wolverine/Publishers/EmailCommandPublisher.cs#L12-L30),
  [`WolverinePublisher.cs:55-62`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/shared/src/Altinn.Notifications.Shared/Publishers/WolverinePublisher.cs#L55-L62)).
- **The claim runs in a transaction that is committed after the publish** (the claim functions lock the row with
  `FOR UPDATE OF … SKIP LOCKED`, [`claimanytimesms.sql:21`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Persistence/Migration/FunctionsAndProcedures/claimanytimesms.sql#L21);
  [`EmailNotificationService.cs:99-135`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Core/Services/EmailNotificationService.cs#L99-L135),
  [`SmsNotificationService.cs:109-127`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Core/Services/SmsNotificationService.cs#L109-L127)). The result handlers write the
  same row later, from the queue.
- **Email and SMS hosts.** Separate ASP.NET hosts (about 3 070 and 1 900 lines of C#) that consume the send queues,
  call Azure Communication Services and Link Mobility, and publish results. Both ship an upstream mock behind a setting
  (`CommunicationServicesSettings:MockEmailClient`
  [`ServiceCollectionExtensions.cs:55`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/email-service/src/Altinn.Notifications.Email.Integrations/Configuration/ServiceCollectionExtensions.cs#L55),
  `SmsGatewaySettings:MockSmsClient` [`ServiceCollectionExtensions.cs:39`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/sms-service/src/Altinn.Notifications.Sms.Integrations/Configuration/ServiceCollectionExtensions.cs#L39)),
  which exists for the Service Bus emulator setup in `getting-started.md`. Instant orders skip the queue: the API
  POSTs to the hosts' HTTP endpoints (`notifications/email/api/v1/instantemail`, `notifications/sms/api/v1/instantmessage/send`;
  [`InstantEmailServiceClient.cs:32`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/InstantEmailService/InstantEmailServiceClient.cs#L32),
  [`ShortMessageServiceClient.cs:32`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/ShortMessageService/ShortMessageServiceClient.cs#L32)).
- **Recipient lookup.** `ContactPointService` calls Profile at registration time and again at processing time:
  `users/contactpoint/lookup` (persons, [`ProfileClient.cs:46`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Profile/ProfileClient.cs#L46)),
  `users/contactpoint/lookupsi` (external identities, :93), `organizations/notificationaddresses/lookup` (official
  organisation addresses, :120) and `units/contactpoint/lookup` (user-registered contact points for a party and a
  resource, :70), then filters the users by a PDP decision for the order's resource
  ([`AuthorizationService.cs:83`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Authorization/AuthorizationService.cs#L83)). Register is called for
  names (`parties/nameslookup`, platform token `platform`/`notifications`,
  [`RegisterClient.cs:57`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Register/RegisterClient.cs#L57)) to fill `$recipientName$`-style
  keywords. A request where no recipient can be reached fails with `422` (`NOT-00001` for the callers above).
  Profile's routes match what Notifications calls, all four anonymous and "internal"
  ([`UserContactPointController.cs:54`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Controllers/UserContactPointController.cs#L54), [`UserContactPointController.cs:75`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Controllers/UserContactPointController.cs#L75),
  [`UnitContactPointController.cs:54`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Controllers/UnitContactPointController.cs#L54), [`OrgNotificationAddressController.cs:36`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Controllers/OrgNotificationAddressController.cs#L36)).
- **State served back.** Postgres schema `notifications` (`orders`, `orderschain`, `emailnotifications`,
  `smsnotifications`, `emailtexts`, `smstexts`, `notificationlog`, `statusfeed`, `resourcelimitlog`,
  `deaddeliveryreports`, lookup `sendingtimepolicy`): order with `processingStatus`
  (`Registered`, `Processing`, `Completed`, `Cancelled`, …) and a `notificationsStatusSummary` whose `links.self` point at
  the per-order notification lists; each notification's `sendStatus` (`Sending`, `Succeeded`, `Delivered`, `Failed_*`)
  with a timestamp; the shipment manifest (one entry per recipient with channel and status); the status feed (a polled
  stream of status changes per creator); the notification log (what the end user sees).
- **Config at runtime.** Key Vault only when four `kvSetting` values are all set; App Insights only with a connection
  string; OTLP only with an endpoint; Maskinporten only for `SendConditionClient`
  ([`ServiceCollectionExtensions.cs:64`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Extensions/ServiceCollectionExtensions.cs#L64)).

## 4. Options

### Option A (chosen): vendor the orders API host, replace the Service Bus publishers with capture fakes

Production `components/api` and `components/shared`, unmodified except two sites, on the shared Postgres.

| What | Production | Local |
| --- | --- | --- |
| Queue to the Email and SMS hosts | Service Bus via Wolverine | the three publisher interfaces implemented by capture fakes; `AddWolverineServices` is not called |
| Results coming back | five Wolverine listeners | the capture fake's responder calls `IEmailNotificationService.UpdateSendStatus` and `ISmsNotificationService.UpdateSendStatus` after the claim has committed, which is exactly what the production result handlers do ([`EmailSendResultHandler.cs:23-45`](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/components/api/src/Altinn.Notifications.Integrations/Wolverine/Handlers/EmailSendResultHandler.cs#L23-L45) is a parse followed by that call) |
| Email and SMS hosts | separate hosts | not run; the instant-order clients stay production code and call two localtest endpoints on the host itself |
| Providers (ACS, Link Mobility) | real | not reached; the capture is the provider |
| Recipient lookup | Profile, Register, PDP | the same HTTP calls against the stack's Profile, Register and PDP |

Pros: all consumer behaviour is production's; the diff against upstream is two sites; no new infrastructure; the
capture is exactly the tester's view. Cons: the Wolverine retry and dead-letter behaviour of the result queues is not
exercised (a result is applied once, in process); anything registered that needs `IMessageBus` would fail at start (none does: the development DI
validation in the scratch start passed).

### Option B: vendor the API host plus the Email and SMS hosts with a broker stand-in

Run all three hosts with the upstream mocks (`MockEmailClient`, `MockSmsClient`) over a real broker: the Azure Service
Bus emulator from `tools/asb-emulator` needs the emulator image and a SQL Server 2022 container
([compose](https://github.com/Altinn/altinn-notifications/blob/a4aa959a5c50094048aceb98af8dccd9db17fca8/tools/asb-emulator/docker-compose.yaml#L4-L28)),
an EULA acceptance, a queue configuration file, and a pre-created set of queues (the host disables Wolverine's system
queues in development). That is four more containers (emulator, SQL Server, Email, SMS) and three images to build in
a stack that runs on a 7.8 GB machine, to reproduce a transport whose behaviour no local consumer reads. There is no
capture either: the mocks answer success and only log, so a tester sees nothing. Wolverine local queues cannot replace
the broker because they are per process. **Rejected**: highest fidelity of the transport, none of the visibility the
task asks for, cost far above the value. Revisit only if a consumer ever needs the dead-letter path.
