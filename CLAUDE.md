# Umbraco.Forms.Automate

Satellite add-on package for [Umbraco.Automate](https://umbraco.com/products/umbraco-automate/) (Umbraco's
core automation/workflow product). This repo contributes **Umbraco Forms**-specific triggers and actions —
it does not run standalone; it is a thin extension loaded into a host site that already has both
Umbraco CMS + Umbraco Automate + Umbraco Forms installed.

Repo: `github.com/umbraco/Umbraco.Forms.Automate`. Azure DevOps project/pipeline: "Umbraco Forms" / 717.

## Architecture

Single small class library, `src/Umbraco.Forms.Automate/Umbraco.Forms.Automate.csproj` (targets `net10.0`,
set via the shared `Directory.Build.props`). Two package dependencies define the whole surface area:
`Umbraco.Automate.Core` (the trigger/action/settings SDK) and `Umbraco.Forms.Core` (Forms' domain model
and services). There is no web project, no controllers, no persistence layer in this repo — everything is
DI-registered classes discovered by the Automate host at startup.

```
src/Umbraco.Forms.Automate/
  Constants.cs                          Sections.Forms = "forms" (RequiredSections gate)
  FormsAutomateComposer.cs              IComposer — DI registration entry point
  Triggers/
    DynamicFormRecordTriggerBase.cs     shared generic base for both triggers
    FormSubmittedTrigger.cs             umbracoForms.formSubmitted
    FormEntryApprovedTrigger.cs         umbracoForms.formEntryApproved
    FormFieldResolver.cs                dynamic schema + runtime field extraction (used by both triggers)
    FormRecordOutput.cs                 shared trigger output DTO
    FormRecordTriggerSettings.cs        shared trigger settings DTO (form-id filter)
  Actions/
    SubmitFormAction.cs + Settings/Output    umbracoForms.submitForm
    ExportEntriesAction.cs + Settings/Output umbracoForms.exportEntries
    DeleteEntryAction.cs + Settings/Output   umbracoForms.deleteEntry
```

### Composition root

`FormsAutomateComposer` (`src/Umbraco.Forms.Automate/FormsAutomateComposer.cs:14-16`) is the *only* DI
wiring in the package — it registers `FormFieldResolver` as transient. It does **not** register the
triggers or actions themselves; those are picked up by Umbraco Automate's own reflection-based discovery
(driven by the `[Trigger(...)]` / `[Action(...)]` attributes — see README "Zero configuration"). If you add
a new trigger/action class with the right attribute and base type, it is automatically live — no composer
edit needed. Only add a composer registration when a class needs a DI-injected collaborator that isn't
itself trigger/action infrastructure (as `FormFieldResolver` is, since it's a plain shared service, not a
`StepType`).

### Triggers: dynamic output schema

Both triggers inherit `DynamicFormRecordTriggerBase<TNotification>`
(`src/Umbraco.Forms.Automate/Triggers/DynamicFormRecordTriggerBase.cs:13-33`), which itself extends
Automate Core's `DynamicOutputNotificationTriggerBase<FormRecordTriggerSettings, TNotification>`. This is
the mechanism behind the "Insert Binding Expression" picker showing `fields.<alias>` entries per form:

- `FormFieldResolver.BuildOutputSchema(formIds)` (`Triggers/FormFieldResolver.cs:63-100`) builds a JSON
  Schema: the static `FormRecordOutput` envelope, plus — only when one or more forms are picked in the
  trigger's settings — a `fields` object unioning the picked forms' field aliases (camelCased, titled by
  the field's caption). This schema is what the flow-editor UI reads at *design time*.
- `FormFieldResolver.ExtractFields(record)` (`Triggers/FormFieldResolver.cs:32-55`) extracts the actual
  submitted values at *runtime*, keyed the same way. Single-valued fields yield a scalar; multi-valued
  fields (checkboxes etc.) yield an array.
- These two methods must stay in lock-step: the schema advertises keys, `ExtractFields` must populate the
  same keys the same way (both camelCase the alias via `JsonNamingPolicy.CamelCase` /
  `PropertyNameResolvers.CamelCase` — do not switch one without the other).
- Leaving the form filter blank matches all forms at runtime, but the *design-time* schema then only shows
  the static envelope — there's no way to enumerate "fields of all forms" in the picker. This is
  intentional (README "How It Works" / "Triggers" section), not a bug to fix.

Both triggers subscribe to Umbraco Forms' own CMS notifications
(`RecordSubmittedNotification`, `RecordApprovedNotification` from
`Umbraco.Forms.Core.Services.Notifications`) directly — there is no bridge/adapter layer. `MapEvent`
(e.g. `Triggers/FormSubmittedTrigger.cs:27-51`) is a 1:1 notification-to-`TriggerEvent` mapper.

### Actions

- `SubmitFormAction` (`Actions/SubmitFormAction.cs`) — validates the form GUID and `FieldValuesJson`
  (a JSON object of **field-GUID → string value**, not alias → value — this differs from the trigger
  output shape, which is alias-keyed), builds a `Record`/`RecordField` graph, and calls
  `IRecordService.SubmitAsync`. All failure paths return `ActionResult.Failed(..., StepRunErrorCategory.Validation)` — there is no "system/unexpected error" category used here; malformed input,
  missing form, and bad JSON are all treated as user/config errors, not runtime failures.
- `ExportEntriesAction` (`Actions/ExportEntriesAction.cs`) — reads from the database, not the search index
  (the index lags a just-submitted entry). `ReadRecords` calls `IFormRecordSearcher.QueryDataBase` with
  `Take = PageSize` (clamped to `[1, 500]`, `:116`), newest first, `States = [Approved]` when `ApprovedOnly`
  is set, and an explicit `StartDate` of 1900-01-01 (the searcher swaps a default date for "the last 2000
  days", which would drop older entries). That gives the entry ids and the total count; the `Record`s
  come from `IRecordStorage.GetRecords` and are re-ordered to the searcher's order, because storage does not
  keep it. It hand-builds a `JsonArray` by parsing each record's own `GenerateRecordDataAsJson()` output
  rather than deserializing-then-reserializing. Like Forms core's export, it keeps only the form's current
  fields and, unless the run's backoffice user has sensitive-data access (no user = no access), replaces
  sensitive field values with the localized "sensitive value" text and sets `memberKey` to `null`.
  `IRecordReaderService` is an optional last constructor parameter that is not used; it only keeps the
  `[Obsolete]` constructor resolvable and goes with that constructor in v21.0.0.
- `DeleteEntryAction` (`Actions/DeleteEntryAction.cs`) — deletes one entry. A blank form or entry setting
  falls back to the trigger's `formId` / `recordUniqueId` bindings. It checks permission before looking
  anything up, so a refused account can't probe for forms or entries: `IFormsSecurity.CanCurrentUserDeleteEntries`
  then `HasAccessToForm`. Inside a run that is the workspace's service account (Automate swaps the
  back-office identity). It reads the entry from the database with `IRecordStorage.GetRecordByUniqueId`, not
  the search index, then calls `IRecordService.DeleteAsync`, which runs the form's "on delete" workflows.
  `Deleted` is `false`, not a failure, when the entry is already gone or a workflow cancels the delete
  (the action reads `record.State` back), so a re-run is safe.

### Constants and section gating

`Constants.Sections.Forms = "forms"` (`src/Umbraco.Forms.Automate/Constants.cs:18`) is applied via
`RequiredSections = [Constants.Sections.Forms]` on every `[Trigger]`/`[Action]` attribute. This hides the
step type from the Automate flow editor for users without access to the Forms backoffice section — since
these steps handle PII (IP address, member key, field values), don't remove this gate when adding new
step types in this package.

## Commands

All commands run from the repo root unless noted. `global.json` pins the .NET SDK to `10.0.100`
(`rollForward: latestFeature`).

```bash
dotnet restore Umbraco.Forms.Automate.slnx
dotnet build Umbraco.Forms.Automate.slnx --configuration Release
dotnet test Umbraco.Forms.Automate.slnx --configuration Release
```

Run a single test class/method:

```bash
dotnet test tests/Umbraco.Forms.Automate.Tests.Unit/Umbraco.Forms.Automate.Tests.Unit.csproj --filter "FullyQualifiedName~FormFieldResolverTests"
```

Pack (mirrors CI's `dotnet pack`, `ContinuousIntegrationBuild`/version handled by Nerdbank.GitVersioning
via `nbgv` in CI — a plain local pack still works but won't get a clean NBGV-derived version unless you've
run `nbgv` yourself):

```bash
dotnet pack Umbraco.Forms.Automate.slnx --configuration Release --no-build --output ./artifacts
```

Run the demo site (Umbraco backoffice + a working Forms + Automate install for manual verification):

```bash
cd demo/Umbraco.Forms.Automate.DemoSite
dotnet run
```

The demo site's Kestrel listener is customized by
`demo/Umbraco.Forms.Automate.DemoSite/Composers/NamedPipeListenerComposer.cs` — in `Development` only, it
adds a named pipe (Windows) / Unix socket listener whose name is derived from the current git branch or
worktree folder name (`GetUniqueIdentifier()`, `Composers/NamedPipeListenerComposer.cs:100-145`), plus a
`GET /site-address` endpoint that returns the resolved HTTPS URL as plain text. This exists so tooling can
find/attach to a *specific* running worktree's demo instance without port-scanning — relevant because this
repo keeps persistent worktrees under `.claude/worktrees/` (`support-17.x`, and ad-hoc feature worktrees).
This is dev-only infrastructure, not part of the shipped package.

## Style Guide

Nothing unusual beyond standard .NET/Umbraco conventions already enforced by the codebase:
`Nullable` + `ImplicitUsings` enabled repo-wide (`Directory.Build.props:9-11`), `GenerateDocumentationFile`
is on for the main project (off for the test project — `tests/.../*.csproj:5`), and every public member in
`src/` has an XML doc comment. Match that when adding new triggers/actions/settings/outputs — public
surface without a `<summary>` will stand out against the rest of the package.

One naming subtlety worth preserving: output/DTO properties that hold values from all-caps domain
concepts are named as normal PascalCase words, not acronyms — e.g. `FormRecordOutput.Ip` (not `IP`),
`RecordUniqueId` (not `RecordUId`/`RecordGUID`). See **Edge Cases** below for why this matters beyond
style.

## Test Bench

`tests/Umbraco.Forms.Automate.Tests.Unit/` — xUnit + Shouldly + Moq, mirroring `src/`'s
`Actions/`/`Triggers/` split. Global usings for `Xunit`, `Shouldly`, `Moq` are set in the test csproj
(`tests/.../Umbraco.Forms.Automate.Tests.Unit.csproj:28-32`), so test files don't need those `using`
statements.

Two different test styles are used depending on what's under test — don't mix them up:

- **Actions** are tested through `Umbraco.Automate.Testing`'s `ActionTestHarness.For<TAction>()` fluent
  builder (`.WithService(mock.Object)`, `.WithSettings(settings)`, `.ExecuteAsync()`) — see
  `tests/.../Actions/SubmitFormActionTests.cs`. This harness resolves the action's constructor
  dependencies from the registered mocks, so you don't hand-construct the action.
- **Triggers** are constructed directly in the test (`new FormSubmittedTrigger(new
  TriggerInfrastructure(Mock.Of<IEditableModelResolver>()), new FormFieldResolver(mock.Object))`) — there
  is no trigger equivalent of `ActionTestHarness` in this codebase currently. If one gets added upstream in
  `Umbraco.Automate.Testing`, prefer it for consistency, but don't invent a local abstraction for it.

`FormFieldResolverTests` builds `Form`/`Field`/`Record` object graphs by hand (see the `FormWith`/`RecordWith`/`RecordFieldWith` helpers at the top of
`tests/.../Triggers/FormFieldResolverTests.cs:12-46`) — Umbraco Forms' domain model has no public test
builders, so these ad-hoc helpers are the closest thing to a fixture. Reuse/extend them rather than
constructing `Form`/`Record` graphs inline in new tests.

CI runs the full test project three times — Windows, Linux, macOS — via a matrix strategy for `main`,
`release/*` and `hotfix/*` builds (Linux only for PRs and feature branches), against the artifact built
once in the `BuildAndPack` stage (not rebuilt per-OS). Keep
tests OS-agnostic (no hardcoded path separators, no OS-specific line endings assumptions).

## Error Handling

Actions follow one convention: on any input/config problem, return
`ActionResult.Failed(exception, StepRunErrorCategory.Validation)` rather than throwing (see
`Actions/SubmitFormAction.cs:42-53,65-68` and `Actions/ExportEntriesAction.cs:39-42`). The one other category in use is
`StepRunErrorCategory.Authentication`: `DeleteEntryAction` returns it when the service account lacks the
Forms "Delete entries" permission or access to the form (terminal, no retries). If you add an action that
can fail for infrastructure reasons (e.g. Forms service unavailable) distinct from bad user input, check
`Umbraco.Automate.Core`'s `StepRunErrorCategory` enum for the right category rather than defaulting
everything to `Validation`.

Triggers have no error-handling story of their own in this package — `MapEvent` is a synchronous, pure
mapping from a CMS notification to a `TriggerEvent`; if the notification's data is malformed that's a
Forms-side bug, not something this package defends against.

## Clean Code

- `FormSubmittedTrigger.MapEvent` and `FormEntryApprovedTrigger.MapEvent` are near-identical (both build a
  `FormRecordOutput` the same way) — this duplication is deliberate, not an oversight: the notification
  types differ (`RecordSubmittedNotification` vs `RecordApprovedNotification`) and `DynamicFormRecordTriggerBase<TNotification>` already factors out everything that *can* be shared (the settings type,
  the dynamic schema resolution). If you add a third trigger with the same output shape, resist adding a
  shared `MapEvent` helper unless a third near-identical copy actually appears — two is not yet a pattern
  here given the base class already absorbs the schema-building complexity.
- `FormFieldResolver` is intentionally the single place that understands "how a Forms field alias becomes
  an Automate binding key." Don't reimplement alias→camelCase conversion elsewhere (e.g. inline in a new
  action) — call into `FormFieldResolver` (making methods `static`/injectable as needed) so the mapping
  stays in one place if the convention ever changes.

## Security

- `RequiredSections = [Constants.Sections.Forms]` on every trigger/action (see **Architecture** above) is
  the access-control boundary for this package — it gates visibility in the flow editor for users without
  Forms section access, because trigger/action output surfaces PII (submitter IP, member key, raw field
  values). Any new step type touching form records must carry this attribute.
- `SubmitFormAction.FieldValuesJson` and `ExportEntriesAction` output both move raw form data (potentially
  PII) through Automate flow bindings/logs. This package doesn't redact or filter — that's a deliberate
  scope boundary (Forms already governs field-level data classification), but be aware if you're asked to
  add e.g. an audit trail or redaction feature that it doesn't exist today.
- `DeleteEntryAction` is also gated by the Forms "Delete entries" permission and form access of the
  service account, not only `RequiredSections`. Its output (`DeleteEntryOutput`) carries only the form id,
  entry id and a `Deleted` bool, no field values.
- Field-value JSON in `SubmitFormAction` is deserialized with `System.Text.Json` and guarded by a
  `try/catch (JsonException)` (`Actions/SubmitFormAction.cs:56-68`) before ever touching Forms services —
  don't remove that guard when refactoring; unguarded `Deserialize` on user/binding-supplied JSON is the
  one place in this package that takes untrusted string input directly.

## Teamwork / Workflow

**Branch model** (shared across all `Umbraco.*.Automate` satellites):
- `main` = the v19 line (CMS 19). Decision 10-12-2026: v18 moved off `main`.
- `support/18.x` = the v18 line (CMS 18).
- `support/17.x` = the v17 line (CMS 17) — **this branch**, checked out as a persistent git worktree at
  `.claude/worktrees/support-17.x`.
- Each release is cut from its own line as `release/YYYY.MM.N` and merged back into the same line. `N` is a
  single counter shared across **all** lines (v19, v18, v17) for the month (e.g. `release/2026.12.1` for
  v19 and `release/2026.12.2` for v18 in the same month — not independent per-line counters).
- GitHub "Latest" release: `main` (v19) is Latest. Releases off `support/18.x` and `support/17.x` always
  pass `--latest=false`.

**PRs**: `azure-pipelines.yml` triggers PR validation only against `main`, `dev` and `support/*` (there's no `dev`
branch currently checked out locally, but the trigger config includes it — likely vestigial from a shared
template; don't be surprised if `dev` doesn't exist). Recent history shows small, single-purpose PRs
merged via GitHub PR (`Merge pull request #9 from umbraco/feature/dynamic-form-fields`, etc.), with fix
branches following `fix/<short-description>` and backport branches following
`backport/<short-description>-<major>` (e.g. `backport/ip-field-alias-17`) — see **Edge Cases** for the
concrete example this pattern came from.

**CI** (`azure-pipelines.yml`, which extends `devops/templates/azure-pipelines-template.yml` from the
shared `umbraco/Umbraco.Build` repo): triggers on push to `main`, `dev`, `support/*`, `release/*`,
`hotfix/*`, `feature/*`. Stages — `BuildAndPack` (restore, build with Nerdbank.GitVersioning stamping the version,
pack, publish the `.nupkg` + full source tree as pipeline artifacts) and `Test` (downloads the
`build_output` artifact, runs `dotnet test`), plus `GenerateSBOM` on `release/*`/`hotfix/*` only:
`umbraco-sbom` with a license policy check (a violation fails the run), uploaded to Dependency-Track as
`Umbraco.Forms.Automate v<major>`. Tick **Generate SBOM and check licenses** at queue time to check
another branch without uploading.

**Publishing** happens on `release/*` and `hotfix/*` builds only: `Prerelease` pushes the package to the
MyGet pre-releases feed, and `Release` pushes it to NuGet.org after someone approves "Wait for manual
approval" in the run. Every other branch skips both — `main` is a public release in `version.json` too,
so `azure-pipelines.yml` gates them by branch rather than leaving the template's `auto`. That includes
`support/*`: it builds but never publishes. The queue-time
**Prerelease to MyGet** / **Release to NuGet.org** parameters override this (e.g. `nightly` pushes a
`main` build to the MyGet nightly feed).

**Release process** — two Claude Code skills automate the mechanics precisely; read them rather than this
summary for exact commands:
- `.claude/skills/release-management/SKILL.md` — cuts a `release/YYYY.MM.N` branch from
  `support/18.x` (v18) or `support/17.x`, bumps `Directory.Packages.props`'s `Umbraco.Automate*` ranges and `version.json` to the
  target major's stable floor (`[X.0.0, X.999.999)`).
- `.claude/skills/post-release-cleanup/SKILL.md` — run only after the release build has published to
  MyGet and NuGet.org; merges `--no-ff` back into the target branch, tags `release-<version>`, creates
  a GitHub Release via `gh release create <tag> --title "<version>" --target <branch> --generate-notes`, patch-bumps
  `version.json` on the target branch for next-cycle nightlies, and deletes the release branch
  (local + remote). Merge-back goes to the release's own line (`support/17.x` for v17) and the
  release passes `--latest=false`.

`nuget.config` sources nuget.org + the Umbraco Nightly and Umbraco Prereleases MyGet feeds, with package
source mapping restricting `Umbraco*` packages to the Umbraco feeds specifically
(`nuget.config:9-23`) — this is how this branch resolves `Umbraco.Automate.Core`: the root range
`[17.0.0, 17.999.999)` (`Directory.Packages.props:15`) resolves to its floor, `17.0.0`.

## Edge Cases

- **The `ip` casing bug is the canonical gotcha in this codebase.** Commit `917bdc4` ("fix: Use lowercase
  'ip' alias for form record IP output field") had to fix a real production issue: `System.Text.Json`'s
  `JsonNamingPolicy.CamelCase` (used both by `FormFieldResolver.BuildOutputSchema`'s envelope generation
  and by the runtime output) camelCases `"IP"` to `"iP"`, not `"ip"` — because the naming policy only
  lowercases the *leading run* of a PascalCase word, and a two-letter all-caps acronym has no lowercase
  tail to anchor on. `FormRecordOutput.Ip` is named `Ip` (title case, not `IP`) specifically so it
  camelCases cleanly to `ip`. `FormSubmittedTriggerTests.OutputSchema_ExposesIpFieldWithLowercaseAlias`
  (`tests/.../Triggers/FormSubmittedTriggerTests.cs:44-55`) is a regression test for exactly this. **Any
  new output property whose logical name is an acronym must be named as a normal word (`Ip`, not `IP`;
  `Url`, not `URL`) or it will silently break the binding-expression picker's advertised key vs. the
  runtime payload's actual key.**
- This fix had to be **backported** to v17 as `backport/ip-field-alias-17` (still visible as a remote
  branch) — a reminder that CMS-version-specific behavior/bug fixes discovered on `main` (v19) generally
  need a matching fix ported to `support/18.x` and `support/17.x` where it applies, even though the lines
  otherwise diverge only in dependency version ranges and target framework.
- **`FormRecordTriggerSettings.FormIds` must stay a collection.** It was originally a `string`, which made
  Automate Core's `SingleValueArrayConverterFactory` throw on any selection of two or more forms — and
  because trigger settings are resolved on the dispatch path, that one automation's exception stopped
  *every* automation using a form trigger (umbraco/Umbraco.Automate#219). `FormIdsJsonConverter`
  (`Triggers/FormIdsJsonConverter.cs`) reads the property, tolerating the JSON-array shape the picker
  (`Forms.PropertyEditorUi.FormPicker.Multiple`) persists plus the single-value and comma-separated shapes
  older automations may hold, and dropping unparseable tokens instead of throwing. Don't "simplify" it to
  one shape, and don't make the property non-nullable — a non-nullable reference type gets an implicit
  `[Required]` from `EditableModelSchemaBuilder`, which would mark an optional filter as required in the UI.
- The demo site (`demo/`) deliberately opts *out* of central package management
  (`demo/Directory.Packages.props: ManagePackageVersionsCentrally=false`) and disables package validation
  (`demo/Directory.Build.props: EnablePackageValidation=false`) — its own `.csproj` pins concrete versions
  directly, including a **floating prerelease** `Umbraco.Automate` (`17.*-*`), unlike the root
  `Directory.Packages.props`'s stable-range approach used for the shipped package. This is intentional: the
  demo needs to run against whatever the latest Automate nightly is, not a pinned release range.
  Because the demo floats Automate, raise its own `Umbraco.Cms` pin when a newer Automate needs a higher CMS, or restore mixes CMS versions without a warning.
  Building the demo site regenerates the `appsettings-schema*.json` and `umbraco-package-schema.json` files in
  `demo/Umbraco.Forms.Automate.DemoSite/`. They are gitignored and untracked, as in the CMS template, so a
  build leaves `git status` clean. Clean's `wwwroot/assets/js/scripts.js` is also rewritten on build; it is
  committed at the installed Clean version (`7.0.8`), so commit it again after a Clean bump.

## Agentic Workflow

- This is a small, single-product repo — most tasks touch exactly one trigger or action file plus its
  paired settings/output DTO and its test file. Read the sibling trigger/action first (there are only two
  of each) before writing a new one; the pattern is consistent enough that deviating without a reason will
  look wrong in review.
- Before changing anything under `Triggers/`, re-read `FormFieldResolver.cs` in full — it's the one file
  where design-time schema and runtime payload must be kept in sync by hand (see **Architecture**).
- Don't add a composer registration for a new trigger/action class itself — only for genuinely new shared
  services those classes depend on (see **Architecture** → Composition root).
- When running tests or the demo site locally, be aware of the persistent worktrees at
  `.claude/worktrees/support-17.x` (and possibly other feature worktrees) — confirm which checkout you're
  actually in before assuming this line's (v17) dependency versions apply.
- Do not touch `Directory.Packages.props`'s `Umbraco.Automate*`/`Umbraco.Forms.Core` version ranges or
  `version.json` outside of the release-management skill's workflow — those are release-process state, not
  everyday dependency bumps.

## Project-Specific Notes

- **This package has no runtime footprint of its own beyond DI registration.** There's no controller, no
  background service, no scheduled job in `src/`. Everything it does happens either (a) synchronously
  inside a CMS notification handler (`MapEvent`) when Forms raises `RecordSubmittedNotification`/
  `RecordApprovedNotification`, or (b) synchronously inside an `ActionBase.ExecuteAsync` call made by
  Automate's own flow-run engine. There is nothing in this repo that polls, schedules, or runs
  independently — all execution is driven by the host (Forms notifications or Automate flow runs).
- **Integration surface with Umbraco Forms** is exactly these Forms services: `IFormService` (form definitions —
  used by `FormFieldResolver`, `SubmitFormAction`, `ExportEntriesAction` and `DeleteEntryAction`),
  `IRecordService` (write path — `SubmitFormAction` and `DeleteEntryAction`), `IFormRecordSearcher` plus
  `IRecordStorage` (read path — `ExportEntriesAction`; `DeleteEntryAction` uses `IRecordStorage` alone for its
  single-entry lookup by unique id, which `IRecordService` has no method for), and `IFormsSecurity`
  (permission checks — `DeleteEntryAction`). If Forms' SDK adds a
  new capability you need, check whether it belongs on one of these existing services before reaching for a
  new one — the package currently keeps its Forms dependency surface intentionally narrow.
- **Known limitation, not a bug**: the binding-expression picker cannot show field suggestions for "all
  forms" — leaving a trigger's form filter blank matches every form at runtime but only exposes the static
  envelope at design time (see **Architecture** → Triggers). This is called out explicitly in the README
  ("Triggers" section) as expected behavior, not something to silently "fix" by e.g. unioning every form's
  fields — that would likely make the schema huge and mostly irrelevant per-flow.
- **`ExportEntriesAction` is not currently paginated across multiple calls** — it takes a single
  `PageSize` (clamped to 500) and returns page 1 only; there's no continuation-token/cursor output. If a
  future request asks for "export all entries," that's a real feature gap, not something already handled
  by a hidden loop.
- The package ships with a marketplace listing (`umbraco-marketplace.json`,
  `umbraco-marketplace-readme.md`) declaring it as `IsSubPackageOf: Umbraco.Forms` — keep those two files
  in sync with README changes if the feature set (trigger/action count, names) changes; they're
  marketplace-facing metadata, not code, but are easy to forget when the file list is skimmed.
