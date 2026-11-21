# Production Profile: API, callers and dependencies

Research date: 2026-10-20 (task 14 of [`../../TODO.md`](../../TODO.md)), for vendoring production Profile; the component
as built is [`../../localtest/components/profile/`](../../localtest/components/profile/README.md). The pins are those of
the research, not of the vendored copy.

## 1. Pins

| Repo | Commit | What was read |
| --- | --- | --- |
| [`Altinn/altinn-profile`](https://github.com/Altinn/altinn-profile/tree/d1f9871c40bf00eda949338957ce4259e4ae5a24) | `d1f9871` (= `origin/main`, 2026-10-19 11:14 +0200, "Document the notification settings DELETE response without a body (#1064)"). The reference clone's checkout is at `de3e9fe` (the pin of the Correspondence plan). This report read `d1f9871` through `git archive` into the scratchpad; the clone was not modified | all of `src/`, `Dockerfile`, `docker-compose.yml`, `dbsetup.sh`, appsettings |
| [`Altinn/dialogporten-frontend`](https://github.com/Altinn/dialogporten-frontend/tree/b04bb5d37da4773412b239bf19e3c15cb72db57d) | `b04bb5d` (= `origin/main`, 2026-10-20). The Arbeidsflate plan read `0011d95` | `packages/bff/src/graphql/{profile,notifications}/service.ts` |
| [`Altinn/app-lib-dotnet`](https://github.com/Altinn/app-lib-dotnet/tree/f7085936) | `f708593` (= `origin/main`, 2026-10-20) | `ProfileClient`, the prefill of `UserProfile`, language and party selection |
| [`Altinn/app-frontend-react`](https://github.com/Altinn/app-frontend-react/tree/acb618f) | `acb618f` (= `origin/main`, 2026-10-20) | profile and `doNotPromptForParty` use, Cypress |
| `Altinn/altinn-correspondence`, `altinn-receipt`, `altinn-dialogporten-adapter`, `dialogporten` | `6dcf561`, `babc0ed`, `0a32985`, `0946da8` (the plans' pins) | grepped for Profile calls |
| Vendored components in this repository | as in each `vendor/UPSTREAM.md` | Profile clients of Authentication, Authorization, Access Management, Notifications, Events, Storage, Register's controllers |
| `Altinn/altinn-studio` | `447e53e` (2026-10-16) | the old localtest's Profile stand-in (reference only) |

## 2. Profile's API at the pin, and who calls it

Routes are under `profile/api/v1/`. Authentication is `JwtCookie` (cookie `AltinnStudioRuntime` or a bearer token,
validated against `GeneralSettings:OpenIdWellKnownEndpoint`,
[`Program.cs:173-193`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Program.cs#L173-L193)).
The policies are defined at
[`Program.cs:195-204`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Program.cs#L195-L204):

| Policy | Meaning |
| --- | --- |
| *user* | `[Authorize]`: any valid Altinn token |
| *PAT* | `PlatformAccess`: a platform access token |
| *enduser~* | `PortalEndUserAccess`: scope `altinn:portal/enduser`, but **feature-toggled**. With `PortalAccessSettings:EnforceAccessCheck=false` (the default) it only logs |
| *party* | `UserPartyAccess`: Register looks up the party id, then the PDP's `parties/{partyId}/validate?userid=` |
| *corr* | scope `altinn:profile/correspondence.notificationsettings.read` |
| *orgres* | PDP decision on resource `altinn-profil-api-varslingsdaresser-for-virksomheter`, action read or write |
| *notE* | `DenyIdportenEpostAuthentication` |
| *dash* | scope `altinn:profile.support.admin` |
| *anon* | no attribute: internal controllers, anonymous by design |

| # | Method and route | Auth | Callers in the stack |
| --- | --- | --- | --- |
| 1 | `GET users/{userId}` | user + PAT | app-lib `ProfileClient.GetUserProfile(int)`, Receipt `ProfileWrapper` |
| 2 | `GET users/byuuid/{userUuid}` | user + PAT | app-lib |
| 3 | `GET users/current` | user + enduser~ | Arbeidsflate BFF `getUserFromCore`, old localtest |
| 4 | `POST users` (body: SSN string) | user + PAT | app-lib `GetUserProfile(string ssn)` |
| 5 | `POST internal/user` (`{userId \| userUuid \| username \| ssn}`) | anon | Authentication `ProfileService`, Authorization `ProfileWrapper`, Access Management `ProfileClient` |
| 6 | `PUT users/current/profilesettings` | user + enduser~ | none |
| 7 | `PATCH users/current/profilesettings` | user + enduser~ | Arbeidsflate (preselected party, show client units, language) |
| 8 | `POST users/contactpoint/lookup` | anon | Notifications `ProfileClient:46` |
| 9 | `POST users/contactpoint/lookupsi` | anon | Notifications `:93` |
| 10 | `POST users/contactpoint/availability` | anon | none |
| 11 | `POST units/contactpoint/lookup` | anon | Notifications `:70` |
| 12 | `POST organizations/notificationaddresses/lookup` | anon | Notifications `:120` |
| 13 | `POST correspondence/units/contactpoint/lookup` | user + corr | Correspondence `AltinnProfileService` |
| 14 | `POST correspondence/organizations/notificationaddresses/lookup` | user + corr | Correspondence |
| 15 | `GET users/current/party-groups/favorites` | user + enduser~ | Arbeidsflate `getFavoritesFromCore` |
| 16 | `PUT, DELETE users/current/party-groups/favorites/{partyUuid}` | user + enduser~ | Arbeidsflate |
| 17 | `GET, POST users/current/party-groups`, `GET, PATCH, DELETE …/{groupId}`, `PUT, DELETE …/{groupId}/associations/{partyUuid}` (7) | user + enduser~ | none at `b04bb5d` |
| 18 | `GET users/current/notificationsettings/parties` | user + enduser~ | Arbeidsflate `getNotificationsettingsForCurrentUser` |
| 19 | `GET users/current/notificationsettings/parties/{partyUuid}` | user + party + enduser~ | none |
| 20 | `GET users/current/notificationsettings/parties/byorgnumber/{orgNumber}` | user + party + scope `altinn:portal/enduser` or `altinn:profile/enduser:notificationsettings.read` (not toggled) | none |
| 21 | `PUT, PATCH users/current/notificationsettings/parties/{partyUuid}` | user + party + enduser~ | Arbeidsflate (PATCH) |
| 22 | `DELETE users/current/notificationsettings/parties/{partyUuid}` | user + enduser~ | Arbeidsflate |
| 23 | `PUT users/current/notificationsettings/private/phonenumber` | – | Arbeidsflate `updateSIPrivatePhoneNumber`: **not in Profile at the pin**. The BFF is ahead of Profile, so this call is a 404 in production test environments too until Profile gains the route (not verified upstream) |
| 24 | `GET users/current/verification/verified-addresses` | user + enduser~ | Arbeidsflate |
| 25 | `POST users/current/verification/send`, `POST …/verify` | user + enduser~ + notE | Arbeidsflate |
| 26 | `GET organizations/{orgNumber}/notificationaddresses/mandatory` | user + enduser~ + orgres(read) | Arbeidsflate `getNotificationAddressByOrgNumber` |
| 27 | `GET …/mandatory/{id}`, `POST …/mandatory`, `PUT, DELETE …/mandatory/{id}` | user + enduser~ + orgres | none at `b04bb5d` |
| 28 | `dashboard/…` (9 GETs) | user + dash | none (the support dashboard) |
| 29 | `GET /health`, `profile/api/v1/error` | anon | studioctl health |

Production semantics of the lookups:

- 8: production drops contact points older than 18 months unless `useStaleContactInfo`, and answers `userId: 0` and
  the `mobileNumberIsOutdated` and `emailIsOutdated` flags.
- 9: production answers every `idporten-email` URN (e-mail from the URN, phone from `self_identified_users`).
- 11 and 13: production returns only addresses users registered for the party (and resource) through endpoint 21.
- 12 and 14: production reads its brreg mirror and falls back to the main unit.
- 26 and 27: need the resource's policy in the Resource Registry; writes go to brreg (section 3).

Nobody else in the stack calls Profile:

- Events has `ApiProfileEndpoint` in its settings but no code reads it.
- Storage, Dialogporten core, the adapter and the app frontend do not call Profile. The app frontend calls the app's own
  `/{org}/{app}/api/v1/profile/user`, which app-lib answers through endpoint 1.

### 2.1 What production's user profile is made of (endpoints 1 to 5)

`UserProfileService.GetUserAndEnrich`
([`UserProfileService.cs:92-160`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Core/User/UserProfileService.cs#L92-L160))
builds the answer in four steps:

1. **Register v2.** `POST register/api/v2/internal/parties/query?fields=person,party,user,si,si.email` with a URN
   (user id, party UUID, username or person identifier). The `person` or self-identified party is mapped to
   `UserProfile` and a v1 `party` by
   [`UserProfileMapper`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Core/User/UserProfileMapper.cs#L43-L95).
   `party.person.telephoneNumber` and `mobileNumber` are always `""`.
2. **`user_preferences.profile_settings`.** This step sets:
   - `language`
   - `doNotPromptForParty`
   - `preselectedPartyUuid`, plus `preSelectedPartyId`, looked up through Register
   - `showClientUnits`, `shouldShowSubEntities`, `shouldShowDeletedEntities`

   With no row the defaults apply: `nb`, `doNotPromptForParty=false`, `shouldShowSubEntities=true`, the rest false.
3. **`contact_and_reservation.person`**, the KRR mirror, for persons. It sets `phoneNumber` from the KRR mobile number,
   plus `email` and `isReserved`. A person with no KRR row has no e-mail and no phone number.
4. **`user_preferences.self_identified_users`** for self-identified users.

Why the seed writes `profile_settings`:

- **`doNotPromptForParty`.** The app frontend uses it to skip the party prompt (`Entrypoint.tsx:95`), and the seed
  sets it `true` for six of eight users. Without seeded `profile_settings` rows every user would be prompted.
- **`language`.** App-lib reads it for the UI language, notifications and signing (`Authenticated.cs:76`,
  `NotificationService.cs:424`), and user 1337 has `nn`. It also needs the seeded row.

## 3. What production Profile needs

| Dependency | Production |
| --- | --- |
| **Postgres** | Npgsql + EF Core, schemas `lease`, `user_preferences`, `contact_and_reservation`, `organization_notification_address`, `professional_notification_settings`, `address_verifications` (6 migrations, [`Migrations/`](https://github.com/Altinn/altinn-profile/tree/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Integrations/Migrations)); applied **only** by `dotnet Altinn.Profile.dll --run-db-migrations` with the admin connection string ([`Program.cs:65-71`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Program.cs#L65-L71), a Kubernetes pre-upgrade hook). Migrations `GRANT … TO platform_profile` by name. Startup throws without both a connection string and a password ([`ServiceCollectionExtensions.cs:46-50`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Integrations/ServiceCollectionExtensions.cs#L46-L50)). The legacy Yuniql folder `Migration/` (39 files) is still copied by the Dockerfile but nothing reads it |
| **Register** | `POST v2/internal/parties/query` (`fields=person,party,user,si,si.email` and `fields=id,uuid,org-id`), `POST v2/internal/parties/main-units`, `GET v1/parties/identifiers?orgs=|uuids=`, each with a platform access token `platform`/`profile` ([`RegisterClient.cs:91, 227, 272, 296`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Integrations/Register/RegisterClient.cs#L227)); ids cached in memory for `CoreSettings:ProfileCacheLifetimeSeconds` (600). **No streams**: Profile does not consume Register's party or role streams |
| **Authorization** | `GET authorization/api/v1/parties/{partyId}/validate?userid=` with the user's token ([`AuthorizationClient.cs:47`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Integrations/Authorization/AuthorizationClient.cs#L47)) for the *party* policy. PEP `PDPAppSI` decision for *orgres* |
| **Notifications** | `POST notifications/api/v1/future/orders/instant/{sms\|email}` with a platform access token `platform`/`profile` ([`NotificationsClient.cs:91-105`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile.Integrations/Notifications/NotificationsClient.cs#L91-L105)), for address verification codes and change notices |
| **Authentication** | OpenID metadata for token validation; `RequireHttpsMetadata=false` **only in `Development`** ([`Program.cs:189-192`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Program.cs#L189-L192)) |
| **KRR (Kontaktregisteret)** | Mirror in `contact_and_reservation.person`, filled only by `KrrSyncJob` → `ContactRegisterUpdateJob` → `IContactRegisterHttpClient` (Maskinporten `krr:global/…`, change log `hentEndringer`), **off by default** (`JobSettings:KrrSyncEnabled=false`, [`JobsServiceCollectionExtensions.cs:75-96`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Extensions/JobsServiceCollectionExtensions.cs#L75-L96)). No live KRR call on a request |
| **brreg (KOF notification addresses)** | Read: `OrgSyncJob` mirrors the change log into `organization_notification_address` (off by default). Write: endpoints 27 call `IOrganizationNotificationAddressUpdateClient` (brreg `kof-reception`, Maskinporten) on every create, update or delete |
| **Maskinporten** | `AddMaskinportenHttpClient<SettingsJwkClientDefinition, IContactRegisterHttpClient, …>` at registration; the JWK is only used when a token is requested |
| **Key Vault** | `config.AddAzureKeyVault` only when `kvSetting:SecretUri` is set ([`Program.cs:95-100`](https://github.com/Altinn/altinn-profile/blob/d1f9871c40bf00eda949338957ce4259e4ae5a24/src/Altinn.Profile/Program.cs#L95-L100)); `PublicSigningKeyProvider` for incoming platform tokens |
| **Application Insights** | only with `ApplicationInsights:ConnectionString` |
| **Leases and jobs** | `PostgresqlLeaseProvider` in schema `lease`; `RecurringJobHostedService` (vendored `ServiceDefaults.Jobs`); jobs wait one interval before their first run |
| **Caches** | `IMemoryCache` for Register ids (600 s) |
| **SBL bridge, Altinn 2, Service Bus, Kafka, Redis** | none at the pin (grep) |
