# Receipt: Application Insights to OpenTelemetry

Upstream: [Altinn/altinn-receipt](https://github.com/Altinn/altinn-receipt) (`../../components/receipt/vendor/`).
Reviewed 2026-10-26 (TODO.md task 53). **Classification: trivial.**

## Upstream today

- **Already OpenTelemetry first.** `src/backend/Altinn.Receipt/Program.cs`, `ConfigureServices`: OpenTelemetry 1.19.1.
  Traces: ASP.NET Core, HttpClient, `RequestFilterProcessor`, `AlwaysOnSampler` in Development. Metrics: ASP.NET Core,
  Kestrel, `System.Net.Http`. Logs: `ILoggingBuilder.AddOpenTelemetry`. Resource: `service.name` `platform-receipt`
  through `AddAttributes`.
- **Azure Monitor only with a connection string** read from Key Vault (`ConnectToKeyVaultAndSetApplicationInsights`,
  only with `kvSetting:SecretUri`): `AddAzureMonitorTelemetryExporters` (`Azure.Monitor.OpenTelemetry.Exporter` 1.10.0).
- No OTLP, no classic SDK, no custom meters.

## Upstream change

The OTLP package 1.19.1 and `UseOtlpExporter()` when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, after the Azure Monitor
block; optionally the environment detector after `AddAttributes`. Risk low. Files: `Program.cs`, the csproj.

## Localtest (done 2026-10-26)

Superseded 2026-10-29 (task 63's follow-up, TODO.md section 63): the `fakes/Otlp/` copy is gone and the site inlines
the rule (the endpoint check, `UseOtlpExporter()` after the environment detector, the `HttpClient.Otlp` filter).
