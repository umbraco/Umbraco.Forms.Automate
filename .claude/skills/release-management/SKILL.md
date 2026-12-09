---
name: release-management
description: Creates a release branch for this Umbraco.Automate satellite - bumps the Directory.Packages.props Automate package ranges and version.json to a release version (stable, or a pre-release while a CMS major is in pre-release) for the chosen Umbraco CMS major line. Use when preparing a new release.
allowed-tools: Bash, Read, Edit, AskUserQuestion
---

# Release Manager (satellite)

Prepares a release branch for this repo. This is a **light** version of the core Umbraco.Automate
`release-management` skill — this repo has a single product, no changelog, and no release manifest,
so there is no version-bump analysis, cascade, or manifest generation to do.

## Branch model

- `main` = the **v18** line (at v19 GA, `main` is expected to become the v19 line; not decided yet)
- `v19/dev` = the **v19** line. Long-lived. Pushes to it build but don't publish. Each release
  (`19.0.0`, ...) is cut from it as a `release/*` branch.
- `support/17.x` = the **v17** line

Releases are cut as `release/YYYY.MM.N` branches. `N` is a single counter shared across **all** lines
in a given month (e.g. `release/2026.07.1` for v18, `release/2026.07.2` for v17 in the same month) —
not a separate counter per line.

## Workflow

1. **Ask which line to release** using AskUserQuestion:
   - v18 (from `main`)
   - v17 (from `support/17.x`)
   - v19 (from `v19/dev`) — see "Releasing v19" below

2. **Fetch latest state:**
   ```bash
   git fetch origin --tags
   ```

3. **Determine the next release number for the current month.** Release branches are deleted after
   merge-back (see `/post-release-cleanup`), so there is no live `release/*` branch or date-based tag
   to list. Instead scan merge commit messages on all lines for this month's releases:
   ```bash
   git log origin/main origin/support/17.x origin/v19/dev --merges --oneline \
     --grep="Merge release/$(date +%Y.%m)\." -E
   ```
   Find the highest `N` used this month across all lines and use `N+1`. If none this month, `N=1`.

4. **Confirm the branch name** with the user (default: computed name, e.g. `release/2026.07.3`).

5. **Create and check out the release branch** from the correct base:
   ```bash
   git checkout -b release/<name> origin/main            # v18
   git checkout -b release/<name> origin/support/17.x    # v17
   git checkout -b release/<name> origin/v19/dev         # v19
   ```

6. **Bump `Directory.Packages.props`:** every `PackageVersion` for `Umbraco.Automate`, `.Core`, or
   `.Testing` → range `[X.0.0, X.999.999)` where `X` is the target line's major version (18 or 17;
   v19 follows the same rule, see "Releasing v19").
   NuGet resolves a range to its floor, so this is what pulls the stable `X.0.0` package rather than a
   prerelease. Floating `X.0.0-*` does NOT work here — it resolves to the highest *prerelease*, never
   the stable release. Leave the product-dependency range (`Umbraco.Forms.Core`) untouched — it is
   managed separately.

7. **Bump `version.json` `"version"`** → stable `X.0.0` (drop any pre-release suffix such as `-rc1`).

8. **Show the diff and commit:**
   ```bash
   git add Directory.Packages.props version.json
   git commit -m "build(deps): Release v<X> against Umbraco.Automate <X>.0.0"
   ```

9. **Report next steps:**
   ```
   ✓ Created release branch: release/2026.07.3
   ✓ Bumped Directory.Packages.props + version.json to 18.0.0

   Next steps:
   - Push: git push -u origin release/2026.07.3
   - CI (azure-pipelines.yml, the shared Umbraco.Build template) runs on push: Build, SBOM and Test,
     then Prerelease pushes the package to MyGet, then Release waits for manual approval and pushes
     it to NuGet.org
   - Approve "Wait for manual approval" in the run's Release stage to push to NuGet.org
   - Once both publish stages are green, run /post-release-cleanup to merge back, tag, and create the GitHub Release
     (for v19.0.0, only after the NuGet.org push: see "Releasing v19")
   ```

## Releasing v19

`v19/dev` already holds the stable values (floors `[19.0.0, 19.999.999)` including `Umbraco.Forms.Core`,
and the release version in `version.json`, `19.0.0` for the first release, `19.0.1` after the patch bump),
so steps 6 and 7 change nothing. Follow steps 1-9 with `X` = 19, and commit with
`git commit --allow-empty -m "build(deps): Release v19 against Umbraco.Automate <version>"`, where
`<version>` is the `version.json` version. Without
`--allow-empty` the commit fails, the release branch has no commit of its own, `/post-release-cleanup`'s
merge says "Already up to date", and there is no merge commit to tag or for step 3's monthly counter scan.
Check that the `version.json` version isn't already published on either feed first. Restore comes from the repo's
`nuget.config`, which may still carry a temporary MyGet source marked `TODO(stopgap)`: a stable package
doesn't depend on it once the 19.0.0 packages are on nuget.org.

**Release to MyGet now, NuGet.org later (decision 09-12-2026).** Push 19.0.0 to MyGet as soon as it is
ready. Do not approve "Wait for manual approval" (the NuGet.org push) until `Umbraco.Cms`, `Umbraco.Forms`
and `Umbraco.Automate` 19.0.0 are all listed on nuget.org. Until then a plain `dotnet add package
Umbraco.Forms.Automate` fails with NU1102 for consumers.

The approval job times out after 3 days (`timeoutInMinutes: 4320`, `onTimeout: 'reject'`, in
Umbraco.Build `devops/stages/release.yml`), which rejects the Release stage. If that happens, or you
reject it, don't re-queue with the defaults: that pushes 19.0.0 to MyGet a second time. Queue a new run
on the same `release/YYYY.MM.N` branch with **Prerelease to MyGet** = `skip` and **Release to NuGet.org**
= `public` (parameters `prerelease` and `release` in `azure-pipelines.yml`), then approve once the three
packages are on nuget.org.

**Cleanup waits.** Keep the `release/YYYY.MM.N` branch until 19.0.0 is on NuGet.org, and run
`/post-release-cleanup` only then. A later pack from the tag would be a non-public version (tags aren't in
`publicReleaseRefSpec`), so the release branch is what the NuGet.org push needs.

## Pre-release path (a major still in pre-release; v19 used it for `-rcN`)

A pre-release is published to **both MyGet and NuGet.org**, labelled `-rcN` (first label
`19.0.0-rc1`). It takes the same pipeline path as a stable release: the `release/*` branch makes it a
public build, the Prerelease stage pushes to MyGet, and the Release stage pushes to NuGet.org after
the manual approval. NuGet.org lists it as a pre-release, so `dotnet add package` skips it unless
`--prerelease` is passed. Steps 1-4 and 9 are the same. Steps 5-8 change as below:

- **Base branch must exist.** If `origin/v19/dev` is missing, stop and ask: don't create it.
- **Automate range** → `[<floor>, 19.999.999)`, where `<floor>` is the Automate pre-release this
  build targets (e.g. `19.0.0-rc1`). It must exist on nuget.org: check that the version is listed there,
  not just on MyGet. It stays a pre-release floor until the stable move below.
- **`version.json`** keeps its pre-release suffix: set it to `<version>`, this package's own next
  unpublished pre-release (usually the one already in the file). Move to stable when CMS, Automate and Forms 19 are stable (v19 did, see "Releasing v19" for the NuGet.org gate). Then
  use the normal v18/v17 steps with `X` = 19: the Automate floors (`[19.0.0, 19.999.999)`), the Forms
  floor and `version.json` (`19.0.0`) move together, in the same commit.
- **The version must not already be published.** A `release/*` branch is a public build, so it
  produces exactly the `version.json` version (`release/*` is in `publicReleaseRefSpec`, so
  `19.0.0-rc1` stays `19.0.0-rc1`). Check both feeds first. After each pre-release,
  `/post-release-cleanup` moves `version.json` on `v19/dev` to the next pre-release (`19.0.0-rc2`).
- Commit message: `build(deps): Release v19 pre-release <version> against Umbraco.Automate <floor>`.
- **Empty diff.** For the first RC on a line, `v19/dev` already holds the rc values (floors
  `[19.0.0-rc1, …)`, `version.json` `19.0.0-rc1`), so steps 6 and 7 change nothing and a plain commit
  fails with "nothing to commit". Commit with `git commit --allow-empty -m "<message above>"`. Without it the
  release branch has no commit of its own, `/post-release-cleanup`'s merge says "Already up to date", and
  there is no merge commit to tag or for step 3's monthly counter scan.
- **Product entry** (`Umbraco.Forms.Core`) is left alone, as for v18/v17. Its pre-release floor
  (`19.0.0-rc1`) is managed by hand when the Forms RC moves. At GA it moves to the first
  stable Forms 19 version: a stable package can't depend on a pre-release (NU5104).
- The pre-release should restore from nuget.org. If a needed pre-release (CMS, Licenses, Forms,
  Automate) isn't on nuget.org, stop and ask: don't add a feed to the shipped repo without a decision.

## Notes

- Always run from repository root.
- Do not add changelog generation, release manifests, or dependency cascade logic — none of that
  exists in this repo, and adding it is out of scope for this skill.
- If `Directory.Packages.props` has no matching `Umbraco.Automate*` entries for some reason, stop and
  ask the user rather than guessing.
