# app-lib payments (Nets Easy): upstreaming

- Upstream: [Altinn/altinn-studio](https://github.com/Altinn/altinn-studio) `src/App/backend` (app-lib 9) and
  [Altinn/app-lib-dotnet](https://github.com/Altinn/app-lib-dotnet) (app-lib 8),
  `src/Altinn.App.Core/Features/Payment/Processors/Nets/`
- Not vendored: the apps bring app-lib themselves. Nothing of it is modified here; the stack points the app's own Nets
  client at the front door's fake by configuration ([`../localtest/README.md`](../localtest/README.md#nets-easy), task 74
  in [`../../TODO.md`](../../TODO.md)).
- Localtest modifications this file accounts for: the fake's second copy of the Payment API at the front door's root
  (`/v1/payments`, the org `v1` reserved), the runners' `NetsPaymentSettings__*` variables on every app, and (task 81)
  the `v8 compatibility:` `ASPNETCORE_AppCodes__PaymentsCallback__0__*` variables on every v8 app.

What app-lib would need so that the fake is pure configuration, and so that a payment test needs no fake at all.

## Phase 1: easy fixes

- [ ] **`NetsClient` joins its paths relatively.** `CreatePayment` posts to `"/v1/payments"` and `RetrievePayment`
      gets `"/v1/payments/{paymentId}"`, absolute paths that drop `BaseUrl`'s path, while `TerminatePayment` puts to
      `"v1/payments/{paymentId}/terminate"`, relative. Make all three relative (`"v1/payments"`), and document that
      `BaseUrl` ends with a slash. Nets' own base URLs have no path, so production is unchanged. Small. Removes: the
      front door's root routes (`NetsApi.Map`'s second `MapPaymentApi`, `NetsApi.RootSegment` and its check in
      `Proxy/RoutesApi.cs`); the base URL then works under any prefix, as every other local fake's.
- [ ] **The webhook is registered on an explicit setting, not on `!IsDevelopment()`.** `NetsPaymentProcessor` adds
      the `payment.checkout.completed` webhook only outside Development. A setting (`NetsPaymentSettings:WebhooksEnabled`,
      default true) that the stack could set lets a Development run exercise the webhook path the fake already
      delivers (goal 4). Small. Removes nothing here; makes the webhook listener testable locally.

- [ ] **app-lib 8 reads the provisioned app codes in Development too** (app-lib-dotnet, a v8 backport).
      `WebHostBuilderExtensions.AddRuntimeConfigFiles` returns early in Development, so a v8 app run by studioctl or
      the Aspire package never reads the `app-codes.json` both runners provision, and the runners also give the
      `PaymentsCallback` code as `ASPNETCORE_`-prefixed variables (task 81). Reading the directory when
      `AppSettings:RuntimeSecretsDirectory` is set explicitly, whatever the environment, would remove them (goal 4).
      Small; v8 is in maintenance, so it may never be worth a release: the variables are marked for removal with v8.

## Phase 2: structural changes

- [ ] **`FakePaymentProcessor` behind an explicit setting**, instead of "registered when the environment is not
      Production", and selectable without changing the app: today an app names its processor in its
      `IOrderDetailsCalculator` (`PaymentProcessorId = "Nets Easy"`), so a test cannot switch an app to the fake
      processor from outside. A setting that substitutes the fake processor for any processor id (or a
      `PaymentSettings:ProcessorOverride`) would let a test run without the Nets fake, though without the browser's
      round trip through a hosted page, which the Nets fake keeps. Medium; needs agreement on the setting. Removes
      nothing here; makes the Nets fake optional for tests that do not need the redirect.
- [ ] **A documented local payment configuration**: the Nets settings section is what registers the Nets processor
      (`GetSection("NetsPaymentSettings").Exists()`), so the stack's base URL also registers the processor in apps
      without payments (harmless: nothing selects it). An explicit `NetsPaymentSettings:Enabled` (default: the
      section exists) would let the runners point the base URL without registering anything. Small. Removes nothing;
      tidies the runners' "every app" choice.

## Stays local

- The fake itself (`localtest/localtest/Nets/`): the Payment API subset, the hosted page, the inspection API, the
  in-memory store. It is the stack's stand-in for a third-party service, like the fake ID-porten and Maskinporten.
- The runners' `NetsPaymentSettings__BaseUrl` and `__SecretApiKey` (studioctl `stackFakes`, Aspire
  `AppEnvironment.StackFakes`): configuration, which is the end state.

Coverage: two localtest modifications, one item each: the root routes and the reserved org, and the v8 app codes
variables (task 81); the runners' Nets variables, the development app codes file and the fake stay local.
