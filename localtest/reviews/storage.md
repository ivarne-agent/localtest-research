# Storage review (2026-10-19, updated 2026-10-20)

Component: [`../components/storage/`](../components/storage/). Reviewer: Claude, on the user's request; fixes
landed in `1dcb31e`, `9feefb2` and `2f577ae`; only the open finding is kept below.

## Summary

The localtest Storage is production Altinn Storage with four pieces swapped out: blobs in files instead of Azure
Blob, an immediate "clean" verdict instead of the file-scan queue, the shared test certificate instead of Key Vault,
and Wolverine's outbox posting to the Dialogporten adapter's `api/localtest/enqueue` (task 10, see the component README,
"Dialogporten outbox"). Business logic, SQL and migrations are production code. The vendored
tree equals upstream `9e72a9f1` except its `LOCALTEST` sites (listed in the component README), and the Dockerfile mirrors upstream's (chiseled
image, non-root). All review findings but one (6, upstream's) are fixed; the remaining differences are deliberate and listed below.

## Dockerfile

Mirrors upstream's line for line since `9feefb2`: pinned `sdk:10.0-resolute` and `aspnet:10.0-resolute-chiseled-extra`
digests, the DbTools build that regenerates the latest migration's functions-and-procedures script during publish
(checked: identical to the committed file apart from the header), `Migration/` copied from the build stage,
`USER $APP_UID` (1654). Deviations are marked `localtest:`: the component layout under `/src`, the overrides, the blob
folder and the environment. No `HEALTHCHECK`: podman builds OCI images, which drop it.

## Fakes and what they replace

| Production | Localtest (`fakes/`) |
| --- | --- |
| Azure Blob (`IBlobRepository`) | `FileBlobRepository`: `{root}/{org}[-NN]/{blobStoragePath}` on the `storage-blobs` volume |
| File-scan queue (`IFileScanQueueClient`) and the scanner | `LocaltestFileScanQueueClient`: production `UpdateFileScanStatus(…, Clean)` at once |
| Key Vault keys for incoming platform tokens (`IPublicSigningKeyProvider`) | The shared test certificate for every issuer |
| Key Vault configuration and Application Insights | Localtest configuration defaults (`LocaltestStorageExtensions.AddLocaltestConfiguration`) |

## Differences from production

| Area | Production | Localtest |
| --- | --- | --- |
| File scan | `Pending` until the scanner reports | `Clean` at once (the upload response still says `Pending`); `Pending` and `Infected` paths cannot be tested |
| Signing keys | Per issuer | One certificate for every issuer |
| A2 bridge | On | Off (`GeneralSettings:DisableA2Endpoints=true`) |
| Caches | App metadata 300 s, texts and titles 3600 s | 30 s |
| `ASPNETCORE_ENVIRONMENT` | Production | `Development`: developer exception page, Debug logging with SQL parameters (`LogParameters=true` from `appsettings.Development.json`), Swagger, no graceful shutdown |
| Internet | — | Studio and metrics endpoints read the org list from `altinncdn.no` |
| Paging `next` links | `https://platform.{Hostname}` | The request's own host |

## Findings

The fixed findings (1 to 5, 7 and 8) are removed from this record.

6. `System.Security.Cryptography.Pkcs` 8.0.1 vulnerability warnings come from upstream's dependencies. Open, upstream's
   (still reported by `dotnet list package --vulnerable --include-transitive` on 2026-11-21: one high, one moderate).
