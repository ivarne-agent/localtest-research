# Shared prerequisites: the app frontend's link to the inbox

The other prerequisites planned here on 2026-10-20 are built (the Maskinporten token endpoint and the shared
`IMaskinportenService` fake, task 4; Authentication as an OIDC provider, task 2; Postgres 18, `84514a3`; Redis, task 9)
or dropped (the committed `altinn-orgs.json`, task 3 won't do), and are described in the component READMEs. What
remains is the app frontend's link to the inbox, a change outside localtest. The app runners have set the
`PlatformFrontendSettings__Arbeidsflate*` links since task 28, which verified the frontend change below on the stack;
its pull request is not opened yet (`TODO.md`, task 28).

## Pins

| Repo | Commit | What was read | Drift since the pin |
| --- | --- | --- | --- |
| [`Altinn/altinn-studio`](https://github.com/Altinn/altinn-studio/tree/447e53eb9797d4fffe63d0c61d05a1f692b4ec48) | `447e53e` (vendored workflow engine pin; app frontend and app backend) | `urlHelper.ts`, `PlatformFrontendSettings.cs`, `AltinnCdnClient.cs`, workflow-engine compose, `images.go` | – |

## 7. App frontend and backend links to the inbox

App frontend ([`urlHelper.ts`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/frontend/src/utils/urls/urlHelper.ts#L35-L38)):
`buildArbeidsflateRedirectUrl` returns `http://${host}/` whenever
[`isLocalEnvironment`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/frontend/src/utils/urls/urlHelper.ts#L17-L19)
matches `local.altinn.cloud(:port)`, before it reads `GlobalData.platformFrontendSettings.arbeidsflateInboxUrl` /
`arbeidsflateDialogUrl`. Those settings come from the app backend's `PlatformFrontendSettings` section
([`PlatformFrontendSettings.cs:53-59`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/backend/src/Altinn.App.Core/Configuration/PlatformFrontendSettings.cs#L53-L59),
bound in [`ServiceCollectionExtensions.cs:205`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/backend/src/Altinn.App.Core/Extensions/ServiceCollectionExtensions.cs#L205),
sent to the browser by [`BootstrapGlobalService.cs:91`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/backend/src/Altinn.App.Core/Features/Bootstrap/BootstrapGlobalService.cs#L91)),
so the backend already carries them; only the local branch ignores them. Used by the instantiate header's inbox link
and the receipt's "go to archive"
([`ReceiptContainer.tsx:180`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/frontend/src/features/receipt/ReceiptContainer.tsx#L180)),
which passes the instance's `dialog.id` data value, the adapter's link back.

Minimal monorepo change (one pull request, outside localtest):

1. `urlHelper.ts`, in `buildArbeidsflateRedirectUrl`: in the local branch, if `settings.arbeidsflateInboxUrl` is set,
   fall through to the template logic (`arbeidsflateDialogUrl` with `{dialogId}`, no party switch when
   `accessManagementChangeAndRedirectUrl` is unset), else keep `http://${host}/`. Three lines; the tests at
   [`urlHelper.test.ts:30-32`](https://github.com/Altinn/altinn-studio/blob/447e53eb9797d4fffe63d0c61d05a1f692b4ec48/src/App/frontend/src/utils/urls/urlHelper.test.ts#L30-L32)
   keep passing (no settings → front page) and gain one case with a configured inbox URL on the local host.
App-lib v8 (`/home/agent/code/app-lib-dotnet`) and the v9 backend: no inbox link anywhere; the only Dialogporten
references are the correspondence reference type and the notification association field, as the earlier research
found. Nothing to change on the backend.
