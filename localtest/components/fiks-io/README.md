# fiks-io

A fake of KS's Fiks IO for apps that use Fiks Arkiv (`Altinn.App.Clients.Fiks`), and the Fiks Arkiv archive at the other
end. Two containers: the **stock RabbitMQ image** as Fiks IO's broker, configured only by files, and **this fake**:
Fiks IO's HTTP API as KS's client calls it (send, catalog), the broker's HTTP auth backend for the integrations' logins,
and an archive that decrypts what it gets and answers `mottatt` and `kvittering` (or an error). Why it is a separate
pair of containers and not part of the front door, what was proved with app-lib's own client and what stops an
unchanged app today: [`../../integration-fakes/README.md`](../../integration-fakes/README.md), section 3. **Draft**: not in
the manifest, no image published, no runner wiring.

| Path | What |
| --- | --- |
| `src/FiksIO.Fake/` | The fake (ASP.NET, JIT): `Program.cs` (the endpoints), `Accounts.cs`, `Broker.cs` (queues, delivery with Fiks IO's headers), `Archive.cs` (decrypt, record, answer) |
| `Dockerfile` | `sdk:10.0-alpine` build, `aspnet:10.0-alpine` runtime, port 8080, user `app` |
| `config/rabbitmq.conf`, `config/enabled_plugins` | The broker: plain AMQP on 5672, the internal user `fiks-io-fake` for the fake, `rabbitmq_auth_backend_http` to `http://fiks-io:8080/rabbitmq/auth/*` for everyone else |
| `config/accounts.json`, `config/keys/` | The accounts: the archive (`f1c5a000-…-00000000a001`, organisation 910075918, with its private key) and the app's client account (`f1c5a000-…-00000000c001`, integration `f1c5a000-…-0000000001d1`, password `localtest`). The keys are **public test material**, generated for this fake, like `../../certs` |
| `try.sh` | Both containers on a network of their own, each port on a free loopback port; prints `api=` and `amqp=`; `./try.sh down` removes them |
| `harness/` | `ks-plain` (KS.Fiks.IO.Client 8.0.2 as app-lib configures it, plain transports), `applib-validate`, `applib` (app-lib's own `FiksIOClient`, TLS) |

## Endpoints

| Request | Does |
| --- | --- |
| `POST /fiks-io/api/v1/send` | KS's `FiksIOSender`: multipart `metadata` + `data`; `IntegrasjonId`, `IntegrasjonPassord`, `Authorization: Bearer` (presence checked, token not verified). Delivers to `fiksio.konto.<receiver>`, answers 202 with `SendtMeldingApiModel`. A message to the archive is decrypted, recorded and answered |
| `GET /fiks-io/katalog/api/v1/kontoer/{id}/offentligNokkel`, `kontoer/{id}`, `kontoer/{id}/status`, `lookup?identifikator=ORG_NO.<n>` | The catalog from `accounts.json` |
| `POST /rabbitmq/auth/user` (and `vhost`, `resource`, `topic`) | The broker's auth backend: `allow` for a known integration id whose password (before the space and the token) matches |
| `GET /fiks-io/localtest/api/messages`, `GET …/accounts` | What was sent (the archive's decrypted files, XML as text) and the accounts |
| `PUT /fiks-io/localtest/api/archive/outcome` `{"outcome": "receipt"\|"error"\|"received"\|"none", "delaySeconds": 0, "description": "…"}`, `DELETE /fiks-io/localtest/api` | The archive's answer from now on; reset |
| `GET /health` | 200 |

## Try it

```sh
podman build -t localhost/localtest-fiks-io:try .
./try.sh                                   # prints api=http://127.0.0.1:<port> and amqp=127.0.0.1:<port>
(cd harness && dotnet run -- ks-plain "$api" "$amqp")
./try.sh down
```

The `applib` mode needs the API on `https://localhost` (port 443) and the broker's TLS listener with a certificate the
process trusts; [the evaluation](../../integration-fakes/README.md#36-what-was-built-and-what-it-proved) shows how it was
run once, and why the stack should not ask that of a developer.

## Known gaps

- One client account for every app; two Fiks apps on one stack would consume each other's replies. Next: an account
  per app, derived from org and app, with a key the runner generates.
- Only the archive answers; messages to a client account are only delivered. No dokumentlager (large payloads), no
  `GetKonto` beyond the fields KS reads, no Fiks Protokoll other than Fiks Arkiv's `arkivmelding.opprett`.
- The answers' XML is KS's own model types serialised, not validated against KS's XSDs.
- The broker's state is in the container (no volume): a restart forgets undelivered messages, which suits tests.
