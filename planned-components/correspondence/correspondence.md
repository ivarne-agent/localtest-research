# Correspondence: consumers and production behaviour

What calls production Correspondence and what a send goes through. The component itself is described in
[`localtest/components/correspondence/README.md`](../../localtest/components/correspondence/README.md), the changes to
upstream in [`localtest/upstreaming/correspondence.md`](../../localtest/upstreaming/correspondence.md).

Research date: 2026-10-20 (task 7 of [`../../TODO.md`](../../TODO.md)). Claims that come from reading code and were not observed are marked
"not verified".

`U` below is `https://github.com/Altinn/altinn-correspondence/blob/6dcf561945f73e8f28f0a95747ee4fafa012aa89`. Paths
without a link are relative to `src/` at that commit.

## 1. Consumers and contract

### 1.1 Endpoints, credentials and who calls them

Every path is under `correspondence/api/v1/` on the platform origin. studioctl already gives apps
`PlatformSettings__ApiCorrespondenceEndpoint = <origin>/correspondence/api/v1/` (`src/cli/internal/cmd/app/env.go:94` in
altinn-studio).

| Consumer | Calls | Credential | What it does with the answer |
| --- | --- | --- | --- |
| **app-lib** `CorrespondenceClient` | `POST attachment` (JSON, returns a Guid); `POST attachment/{id}/upload` (raw `application/octet-stream`); `GET attachment/{id}` polled once a second, up to 60 times, until `Published`; `POST correspondence` (JSON with `existingAttachments`, not the multipart `upload`); `GET correspondence/{id}/details` | Bearer with scopes `altinn:serviceowner/instances.read`, `instances.write` and `altinn:correspondence.write` (`CorrespondenceAuthenticationMethod.Default()`). **On localtest** (`GeneralSettings:HostName` is `local.altinn.cloud`) app-lib does not use Maskinporten. It calls `GET /Home/GetTestOrgToken?org=…&orgNumber=991825827&authenticationLevel=3&scopes=…` (`AuthenticationTokenResolver.cs:70-90`). Also sends `Ocp-Apim-Subscription-Key`, which is ignored | only HTTP 200 counts as success |
| app-lib `SigningCallToActionService` (`SigningService.cs:113`) | the client above, a correspondence with a notification and no attachments, to each signee | as above | all exceptions are caught: the signee gets `HasBeenMessagedForCallToSign=false`, the UI shows "notification failed", and the process continues |
| app-lib `SigningReceiptService` (`SigningUserAction.cs:170`) | a receipt with the signed data elements as attachments | as above | logged only |
| Test apps | only `signering-brukerstyrt`: `correspondenceResource` `apps-correspondence-integrasjon4` and `-integrasjon2` (`config/process/process.bpmn:56, 92`) | | its e2e spec does not check notification status (grep) |
| **Dialogporten end user / Arbeidsflate** (frontend, through URLs Correspondence wrote into the dialog, `Integrations/Dialogporten/Mappers/CreateDialogRequestMapper.cs:213, 461-512, 585-619`) | `GET correspondence/{id}/content`; `GET confidential-reminders?languageCode=`; `POST {id}/confirm`; `DELETE {id}/purge`; API actions `GET {id}` and the downloads | `Bearer <dialog token>`. Correspondence validates it with the `DialogportenScheme`, using EdDSA keys from `{PlatformGatewayUrl}/dialogporten/api/v1/.well-known/jwks.json` (`API/Auth/EdDsaSecurityKeysCacheService.cs:63`). `RecipientScopePolicy` needs an `iss` that contains "dialogporten" and an `a` claim with `read` (`API/Auth/DependencyInjection.cs:317-324`) | shown in the inbox |
| Arbeidsflate attachment links | `GET {id}/attachment/{aid}/download`, `GET {id}/attachments/downloadall` | plain browser navigation. The `AllSchemes` cascade tries the Altinn JWT, then the dialog token, then challenges with **OIDC against Altinn Authentication** (`AltinnIdProviderSettings` client) and comes back with `?session=` (`API/Auth/CascadeAuthenticationHandler.cs:40-75`, `DependencyInjection.cs:92-240`) | file download |
| Arbeidsflate BFF | `POST {id}/forward` (dialog token); `GET {id}/forward/check` (raw ID-porten token) | | task 11 |
| **Notifications** (reverse call) | `GET {id}/notification/check` and `…/check/main`, the `conditionEndpoint` Correspondence puts on each order (`Application/CreateNotificationOrder/CreateNotificationOrderHandler.cs:381-392`; skipped when the host is `localhost`) | the **Maskinporten** scheme only, with scope `altinn:system/notifications.condition.check`. The stack's Notifications sends a raw token from the fake Maskinporten (no exchange) | decides whether the notification still goes out |
| Dialogporten, the adapter, Resource Registry, Events, Register, Storage | none (grep at the pins) | | |
| The old localtest (`src/Runtime/localtest`) | **nothing**: no Correspondence route, no emulation, no Maskinporten token endpoint. Its `GetTestOrgToken` had no `iss` and put scopes in `urn:altinn:scope`, so Correspondence would have refused it anyway | | |

The `Sender` policy (`API/Auth/DependencyInjection.cs:280-309`) accepts a token whose `iss` contains "altinn" and
whose `scope` contains `altinn:correspondence.write`. A token from `maskinporten.no` also needs `altinn:serviceowner`.
Verified on the stack (2026-10-20): `/Home/GetTestOrgToken?scopes=…altinn:correspondence.write` returns a token with:

- `iss` `http://local.altinn.cloud:8000/authentication/api/v1/openid/`
- `scope` as requested
- `urn:altinn:org` `ttd`
- `consumer` `{"ID":"0192:991825827"}`

The scratch host accepted that token: `GET correspondence/{random}/details` returned 404 `CORR-01001`, not 401.

A side effect of the policy shape: the fake Maskinporten's issuer `http://local.altinn.cloud:8000/localtest/api/maskinporten/`
contains "altinn" but not "maskinporten.no". A raw fake-Maskinporten token with `altinn:correspondence.write` therefore
passes the `Sender` policy without `altinn:serviceowner`, which production would demand. It fails the `Recipient`
policy, which production would accept with `altinn:correspondence.read`. No consumer in the stack sends such a token.
The component README lists it under "Differences from production".

### 1.2 What the sender's request goes through

`POST correspondence` with the app's token:

1. Validation: the Resource Registry lookup, which must be type `CorrespondenceService` (`AltinnApp` is allowed for
   transmissions on an existing dialog), returns 400 `CORR-01036` for an unknown resource (seen in the scratch run).
2. Authorization (`Integrations/Altinn/Authorization/AltinnAuthorizationService.cs:146-195`). With the `altinn:serviceowner`
   scope and a `consumer` org number equal to the resource's competent authority, the PDP is bypassed. The app's
   scopes do not include `altinn:serviceowner`, so the **PDP decides** on action `write`, with subject attributes taken
   from the token's `urn:altinn:*` claims.
3. The KRR check for person recipients (`InitializeCorrespondenceValidationHelper.cs:416`).
4. Register lookups for the recipients.
5. The rows, then Hangfire jobs: the dialog (`InitializeCorrespondencesHandler.cs:211-262`), then the publish at
   `RequestedPublishTime` (`Helpers/HangfireScheduleHelper.cs:25-75`), the notification order, events, and due date,
   expiry and confidential-reminder jobs.

The publish job (`PublishCorrespondenceHandler.cs:52-85`) looks the sender and recipient up in Register, requires the
dialog, and checks KRR again. It then sets `Published` or `Failed`, orders the notifications
(`SendNotificationOrderHandler`), and polls Notifications for delivery 5 minutes after the send time
(`SendNotificationOrderHandler.cs:28, 152`).

## 2. Timing and job behaviour worth knowing

- **Order of a send:**
  1. `POST correspondence` returns `Initialized` at once.
  2. The dialog job runs within Hangfire's 5 s polling.
  3. The publish job runs at `max(RequestedPublishTime, now)`.
  4. Notifications are ordered by the publish job.
  5. Notifications' capture delivers them within seconds.
  6. The delivery check comes 5 minutes after the send time (a constant), then follows its backoff.

  A tester sees `Published` a few seconds after the send, and the notification `Delivered` in the Notifications inbox
  long before Correspondence's own notification status says so.
- **When Dialogporten fails:** `CreateDialogportenDialog` uses Hangfire's default `AutomaticRetry` (10 attempts with
  growing delays), then `Delete`, and only then does the publish continuation run and set `Failed`. A dialog that
  cannot be created therefore leaves the correspondence in `Initialized` for a long time. The inspection API shows the
  failed job (`jobs`). The retry schedule is upstream's and not shortened (no directive).
- **Non-production values upstream already applies** because the environment is not `Production`:
  - the reminder notification after 1 day (production 7, `CreateNotificationOrderHandler.cs:217`)
  - the unread-confidential check after 1 minute (production 7 days, `InitializeCorrespondencesHandler.cs:189-191`)
  - the minimum attachment expiry of 1 day (production 14, `AttachmentHelper.cs:224`)
