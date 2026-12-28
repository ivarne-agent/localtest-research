# Vendored copy of Altinn/altinn-auth (Authentication)

```json vendor-sync
{
  "repository": "Altinn/altinn-auth",
  "branch": "main",
  "commit": "d4b0d58088644b507e7ad7ce12d71b57e7290002",
  "date": "2026-12-17",
  "paths": [
    ".editorconfig",
    "containers/Dockerfile.aspnet-builder",
    "containers/Dockerfile.aspnet-runtime",
    "global.json",
    "src/Altinn.ruleset",
    "src/Directory.Build.props",
    "src/Directory.Build.targets",
    "src/Directory.Packages.props",
    "src/Stylecop.json",
    "src/apps/Altinn.Authentication",
    "src/apps/Directory.Build.props",
    "src/apps/Directory.Build.targets",
    "src/pkgs/Directory.Build.props",
    "src/pkgs/Directory.Build.targets",
    "src/pkgs/Directory.Packages.props",
    "src/pkgs/JWTCookieAuthentication"
  ],
  "group": "altinn-auth",
  "local": "directives",
  "mirrors": [
    {
      "upstream": "containers/Dockerfile.aspnet-builder",
      "ours": "Dockerfile"
    },
    {
      "upstream": "containers/Dockerfile.aspnet-runtime",
      "ours": "Dockerfile"
    },
    {
      "upstream": "src/apps/Altinn.Authentication/containers/Dockerfile.api",
      "ours": "Dockerfile"
    }
  ],
  "watch": ["src/apps/Altinn.Authentication/docker-bake.hcl"],
  "projects": [
    "src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication"
  ],
  "follow": [],
  "reminders": [
    "grep the new tree for cookies written other than through `Response.Cookies`: `grep -rn 'Set-Cookie\\|HeaderNames.SetCookie' vendor/src/apps/Altinn.Authentication/src` must find nothing (the cookie policy in `fakes/Cookies/` sees only `Response.Cookies`; `reviews/cookies.md`)"
  ]
}
```

<!-- vendor-sync:begin pin -->

- Repository: https://github.com/Altinn/altinn-auth
- Commit: [`d4b0d58088644b507e7ad7ce12d71b57e7290002`](https://github.com/Altinn/altinn-auth/tree/d4b0d58088644b507e7ad7ce12d71b57e7290002) (main, 2026-12-17)

<!-- vendor-sync:end pin -->
- Copied paths, relative layout preserved: `src/apps/Altinn.Authentication/`, `src/pkgs/JWTCookieAuthentication/`
  (referenced by relative path from the host csproj), and the build files on the path from the repository root:
  `.editorconfig`, `global.json`, `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`
  at the root, `src/`, `src/apps/` and `src/pkgs/` levels where they exist.
- Copied with `rsync` of a clean checkout, no subtree (later syncs: `tools/vendor-sync.py sync`, task 58); identical to `git archive` of the commit (checked
  2026-10-19). The first commit holds the files unmodified; every later change inside this
  folder is a `#if !LOCALTEST` / `#else` / `#endif` block, production code first, or a pure `#if LOCALTEST` addition.

## Directive sites

<!-- vendor-sync:begin sites -->

| File                                                                                                        | Lines     | Kind        | First line of the `LOCALTEST` branch                                                        |
| ----------------------------------------------------------------------------------------------------------- | --------- | ----------- | ------------------------------------------------------------------------------------------- |
| `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/AuthenticationHost.cs`                   | 293-295   | addition    | `Altinn.Platform.Authentication.Localtest.LocaltestAuthenticationExtensions....`            |
| `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/AuthenticationController.cs` | 434-442   | replacement | `string trustedWellKnown = Localtest.Maskinporten.LocaltestMaskinportenIssuers....`         |
| `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/AuthenticationController.cs` | 460-464   | replacement | `if (IsValidIssuer(issOriginal, trustedWellKnown, trustedWellKnown))`                       |
| `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/AuthenticationController.cs` | 491-496   | replacement | `if (OrgIsDigDirAndTestIsTrue(org, test \|\| (originalPrincipal.FindFirstValue(...`         |
| `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/Controllers/AuthenticationController.cs` | 1053-1066 | replacement | `if (!string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)` |
| `src/pkgs/JWTCookieAuthentication/src/Altinn.Common.Authentication/JwtCookie/JwtCookieHandler.cs`           | 281-286   | replacement | `new HttpDocumentRetriever { RequireHttps = Options.RequireHttpsMetadata });`               |

<!-- vendor-sync:end sites -->

Three site files, two under `src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication/`:

- `AuthenticationHost.cs`: a pure addition, `AddLocaltestAuthentication(builder)` right before `AddPersistanceLayer()`.
- `Controllers/AuthenticationController.cs`: `IsSafeSameOrSubdomainHttps`, whose `#else` also accepts http (the stack
  is plain http); and three blocks in `AuthenticateMaskinportenToken` (TODO.md task 67): the token's `iss` picks one of
  the manifest's trusted Maskinporten instances, whose keys alone validate it, the issuer check against that instance,
  and an app's local client (`<org>-localtest`) acting as `ttd` as with `test=true` (the component README, "Directive
  sites").

and one in the shared library `src/pkgs/JWTCookieAuthentication/`:

- `JwtCookie/JwtCookieHandler.cs`, `GetOidcConfiguration`: the provider metadata's `HttpDocumentRetriever` takes
  `RequireHttps` from the handler's `RequireHttpsMetadata` (false in Development, as the image runs), so a bearer
  token with the fake ID-porten's issuer reaches `exchange/id-porten` instead of a 500.

## Syncing

Run it for the group: Authentication, Authorization and Access Management vendor one `Altinn/altinn-auth` commit and
share libraries (`Api.Contracts`, `ABAC`, `PEP`): they are the group `altinn-auth`, which the tool moves as one (`sync
altinn-auth`, or any of the three). `python3 localtest/tools/vendor-sync.py sync altinn-auth` from the repository root
stages the sync and prints what to triage, build and verify; the agent finishes it by hand as
[`docs/vendor-sync.md`](../../../docs/vendor-sync.md) describes (resolve, `check`, build, verify, two commits). Without
`--to` it takes the head of `main`. The metadata block above drives it: the copied `paths`, the `mirrors` it merges or
reports, the `watch`ed paths, the `projects` to build, the package versions that `follow` the host, and the `reminders`
it prints.

`../Dockerfile` follows the release image: `src/apps/Altinn.Authentication/docker-bake.hcl` builds
`src/apps/Altinn.Authentication/containers/Dockerfile.api` on the shared `containers/Dockerfile.aspnet-builder` and
`-runtime` (Ubuntu SDK, chiseled `aspnet` runtime), and the k8s manifests deploy that image. Podman has no bake, so the
three files follow each other in `../Dockerfile`, as in Access Management's, and every deviation is marked `localtest:`.
The tool prints each changed hunk of the three (`mirrors`, no merge) to carry over by hand. The app folder's own
`Dockerfile` is still copied but no longer followed; the bake file is watched. Decided at the 2026-12-04 sync
(`189fab6`), when the bake file's default group started building the image.

The cookie policy in `../fakes/Cookies/` removes `Secure` on http only from cookies appended or deleted through
`Response.Cookies` (`../../../reviews/cookies.md`, task 21b); none is written otherwise at this pin, and a reminder
greps the new tree for a raw `Set-Cookie` header at every sync.
