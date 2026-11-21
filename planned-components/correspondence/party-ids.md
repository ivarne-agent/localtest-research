# Party ids: Correspondence's 8-or-10-digit rule and the stack's 6-digit seed

## Status (2026-10-27)

- **Closed.** Option (c) landed upstream as Altinn/altinn-correspondence#2157 (`d2dc912`, 2026-10-22):
  `CreateDecisionRequest` and `CreateUserContactPointDecisionRequest` pass `urn:altinn:partyid:{id}`. Correspondence was
  synced to `d2dc912` and the `XacmlRequestFactory.cs` site of option (b) removed in task 58's follow-up
  ([`../../TODO.md`](../../TODO.md) task 58); the smoke test's app-lib and recipient checks prove the 6-digit ids pass
  without it. The rest of this page explains why the seed keeps its 6-digit ids and lists what is still open.

## Why the seed keeps 6-digit ids

- **Is an 8-digit seed the "right" long-term fix because production is 8 digits? No.** Production is not "8
  digits". It is 8-digit Altinn 2 ids (`5xxxxxxx` in every docs example) plus 10-digit Altinn 3 ids from 1 000 000 001
  upwards. Register's contract has no length. The length rule exists only in Correspondence.
  - **Renumbering costs:** this repository (about 175 references in 23 files), the monorepo's Cypress config and the old
    localtest's data, the docs' `testData.json` examples, and every app `testData.json` that keys roles by `500000`.
  - **It still fixes nothing for app-supplied parties:** `signering-brukerstyrt`, the only app that sends correspondence,
    brings its own 6-digit parties (600000-700002).

## History of the rule (from the GitHub API)

| Date | Commit / PR | Author | What changed for party ids |
| --- | --- | --- | --- |
| 2024-11-21 | `50f82fd` [#511](https://github.com/Altinn/altinn-correspondence/pull/511) | CelineTrammi | `StringExtensions` created: organisation number and NIN by length only |
| 2025-12-10 | `d5752fd` [#1574](https://github.com/Altinn/altinn-correspondence/pull/1574) "Use end user party for activity and status logs" | Ceredron | `IsPartyId` introduced: **URN prefix only** |
| 2025-12-11 | `52d16d9` [#1594](https://github.com/Altinn/altinn-correspondence/pull/1594) | Roar Mjelde | `WithUrnPrefix` uses `IsPartyId` |
| 2025-12-12 | `09a9f2b` [#1595](https://github.com/Altinn/altinn-correspondence/pull/1595) "Report purged activities synchronously" | Ceredron, Roar Mjelde | "Fixed IsPartyId to be more lenient": **or 8 digits**. No issue or discussion about the length; CodeRabbit's summary: "Added support for numeric party ID format (8-digit numbers)" |
| 2026-02-13 | `1bcfdc7` [#1736](https://github.com/Altinn/altinn-correspondence/pull/1736) "Support for SI-users" | axely123 | `CreateDecisionRequest` resolves **e-mail parties** to a bare party id through Register; the factory gets its `IsPartyId` branch |
| 2026-02-26 | `79f020e` [#1762](https://github.com/Altinn/altinn-correspondence/pull/1762) "Support legacy selfidentified users" | axely123 | The condition becomes `!party.IsPartyId()`: **every** organisation and person is resolved to a bare party id. From here on every PDP request names the party by its party id |
| 2026-06-01 | `a5ade65` [#1973](https://github.com/Altinn/altinn-correspondence/pull/1973) | axely123 | Register v2 only (`GetPartyId()`) |
| 2026-06-29 | issue [#2041](https://github.com/Altinn/altinn-correspondence/issues/2041) | Ceredron | "PartyId har i A3 blitt utvidet til å kunne ha 10 tegn. Vi må derfor endre valideringen vår her" |
| 2026-06-30 | `44b6453` [#2042](https://github.com/Altinn/altinn-correspondence/pull/2042) "increased partyid length to 10" | MagnusHAa | **or 10 digits**. The PR template ticks "automated test added"; no test touches `IsPartyId` |
| 2026-06-30 | [#2043](https://github.com/Altinn/altinn-correspondence/pull/2043) "Use URN prefix if available" | Ceredron | Factory: the `urn:altinn:partyid` prefix is matched first ("It used to come in without it, but now it should come with it") |
| 2026-05-08 | [altinn-register#858](https://github.com/Altinn/altinn-register/pull/858) "feat: create party-id" | Aleksander Heintz | `register.party_inc_id_seq` `START WITH 1000000001` (`Migration/v0.55-mk-party/01-party-inc-id-seq.sql`): parties created in Altinn 3 get 10-digit ids. This is the cause of #2041 |

Reading of the authors' reasoning: nobody chose "8 or 10" as a policy. The length test is the narrowest pattern that
matched the ids the team saw: Altinn 2 ids in production and tt02 (`5xxxxxxx`), then Altinn 3's
`1 000 000 001`+. It was widened when production broke. Related history:

- [#432](https://github.com/Altinn/altinn-correspondence/issues/432) (closed, 2024) planned to use the party UUID
  internally.
- [#1334](https://github.com/Altinn/altinn-correspondence/issues/1334) moved away from party id as the Events subject.

## Open questions for the product owner

3. Keep 6-digit party ids in the seed as a documented localtest property (a sentence in `localtest/testdata/README.md`:
   "party ids are any positive integer; production has 8-digit Altinn 2 and 10-digit Altinn 3 ids")?
4. Add 8- and 10-digit parties to the seed for coverage, without renumbering (would have caught this in the smoke test)?
5. Should the monorepo's Cypress config drop the `userId.partyId` pairs in favour of the existing display-name login, so
   the seed's ids stop being a cross-repository contract? Not needed for this fix.

