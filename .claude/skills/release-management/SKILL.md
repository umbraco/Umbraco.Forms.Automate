---
name: release-management
description: Creates a release branch for this Umbraco.Automate satellite - sets the Directory.Packages.props Automate package ranges and version.json to the release version for the chosen line (v19 from main, v18 from support/18.x, v17 from support/17.x). Use when preparing a new release.
allowed-tools: Bash, Read, Edit, AskUserQuestion
---

# Release Manager (satellite)

Prepares a release branch for this repo. This is a **light** version of the core Umbraco.Automate
`release-management` skill — this repo has a single product, no changelog, and no release manifest,
so there is no version-bump analysis, cascade, or manifest generation to do.

This skill is the same on `main`, `support/18.x` and `support/17.x`, and the same in all six
Umbraco.*.Automate satellites apart from the product names. Change it on every branch, in every
satellite, together.

## Branch model

- `main` = the **v19** line, and the default branch. Pushes to it build but don't publish.
- `support/18.x` = the **v18** line
- `support/17.x` = the **v17** line

Releases are cut as `release/YYYY.MM.N` branches. `N` is a single counter shared across **all** lines
in a given month (e.g. `release/2026.07.1` for v19, `release/2026.07.2` for v18 in the same month) —
not a separate counter per line.

Work in the target line's own checkout: the main checkout for `main`, or the line's worktree
(`.claude/worktrees/support-18.x`, `.claude/worktrees/support-17.x`) for a support line. Check
`git branch --show-current` first: a support worktree may be on a fix branch. If there is no
worktree for the line, use a temporary one (step 5).

## Steps

1. **Ask which line to release** using AskUserQuestion:
   - v19 (from `main`)
   - v18 (from `support/18.x`)
   - v17 (from `support/17.x`)

   Also ask whether it's a patch or a minor release (a minor release adds a feature).

2. **Fetch latest state:**
   ```bash
   git fetch origin --tags
   ```

3. **Determine the next release number for the current month.** Release branches are deleted after
   merge-back (see `/post-release-cleanup`), so there is no live `release/*` branch or date-based tag
   to list. Instead scan merge commit messages on all lines for this month's releases. The
   `for-each-ref` lists only the line branches that exist, so a missing one doesn't break the scan:
   ```bash
   git log $(git for-each-ref --format='%(refname:short)' refs/remotes/origin/main \
       refs/remotes/origin/support/18.x refs/remotes/origin/support/17.x) \
     --merges --oneline --grep="Merge release/$(date +%Y.%m)\." -E
   ```
   Find the highest `N` used this month across all lines and use `N+1`. If none this month, `N=1`.

4. **Confirm the branch name** with the user (default: computed name, e.g. `release/2026.07.3`).

5. **Create and check out the release branch** from the correct base. If the line's base branch is
   missing on origin, stop and ask the user: don't create it.
   ```bash
   git checkout -b release/<name> origin/main            # v19
   git checkout -b release/<name> origin/support/18.x    # v18
   git checkout -b release/<name> origin/support/17.x    # v17
   ```
   Cutting the branch moves the current checkout. To keep a checkout where it is, use a temporary
   worktree instead: `git worktree add <tmp> -b release/<name> origin/<line>`, run steps 6-8 there,
   and remove it after the push (`git worktree remove <tmp>`).

6. **Check `Directory.Packages.props`:** every `PackageVersion` for `Umbraco.Automate`, `.Core`, or
   `.Testing` must be the range `[X.0.0, X.999.999)`, where `X` is the line's major version (19, 18
   or 17). The line usually holds it already, so this changes nothing. NuGet resolves a range to its
   floor, so this is what pulls the stable `X.0.0` package rather than a prerelease. Floating
   `X.0.0-*` does NOT work here — it resolves to the highest *prerelease*, never the stable release.
   Leave the product dependency (`Umbraco.Forms.Core`) untouched — it has its own floor per line,
   managed separately.

7. **Set `version.json` `"version"`** to the version this release ships. After each release,
   `/post-release-cleanup` patch-bumps the line, so the line usually holds it already. For example,
   `support/18.x` at `18.0.1` releases `18.0.1`. Keep that version, with two exceptions:
   - A stable release drops any pre-release suffix (`20.0.0-rc2` → `20.0.0`). A pre-release keeps its
     suffix (see "Pre-release path" below).
   - A minor release raises the minor version (`18.0.1` → `18.1.0`).

   Never set it back to `X.0.0` once `X.0.0` has shipped: that republishes a version the feeds
   already have. A `release/*` build packs exactly this version (`release/*` is in
   `publicReleaseRefSpec`), so check it isn't on NuGet.org or MyGet first. Match the quoted version
   exactly, because `"19.0.0-rc1"` contains `19.0.0`:
   ```bash
   curl -fsS https://api.nuget.org/v3-flatcontainer/umbraco.forms.automate/index.json \
     | grep -F '"<version>"'
   curl -fsS https://www.myget.org/F/umbracoprereleases/api/v3/flatcontainer/umbraco.forms.automate/index.json \
     | grep -F '"<version>"'
   ```
   If either prints a line, the version is already published: stop and ask the user. If `curl` itself
   fails (no network, feed down), stop and ask too: empty output then doesn't mean "not published".

8. **Show the diff and commit:**
   ```bash
   git add Directory.Packages.props version.json
   git commit -m "build(deps): Release v<version> against Umbraco.Automate <X>.0.0"
   ```
   `<version>` is the `version.json` version (e.g. `19.0.1`, `18.1.0`). Steps 6 and 7 usually change
   nothing, because the line already holds the release values. That's true for every patch release.
   Then the commit fails with "nothing to commit", so commit with
   `git commit --allow-empty -m "<message above>"` instead. Without it the release branch has no commit
   of its own, `/post-release-cleanup`'s merge says "Already up to date", and there is no merge commit
   to tag or for step 3's monthly counter scan.

9. **Report next steps:**
   ```
   ✓ Created release branch: release/2026.07.3
   ✓ Release commit on release/2026.07.3, version.json at 19.0.1 (empty commit if nothing changed)

   Next steps:
   - Push: git push -u origin release/2026.07.3
   - CI (azure-pipelines.yml, the shared Umbraco.Build template) runs on push: Build, SBOM and Test,
     then Prerelease pushes the package to MyGet, then Release waits for manual approval and pushes
     it to NuGet.org
   - Approve "Wait for manual approval" in the run's Release stage to push to NuGet.org
   - Keep the release branch until the NuGet.org push is done, then run /post-release-cleanup to
     merge back, tag, and create the GitHub Release
   ```

## Approval and re-runs

The NuGet.org approval job times out after 3 days (`timeoutInMinutes: 4320`, `onTimeout: 'reject'`,
in Umbraco.Build `devops/stages/release.yml`), which rejects the Release stage. If that happens, or
the approval is rejected, don't re-queue with the defaults: that pushes the version to MyGet a second
time. Queue a new run on the same `release/YYYY.MM.N` branch with **Prerelease to MyGet** = `skip` and
**Release to NuGet.org** = `public` (parameters `prerelease` and `release` in `azure-pipelines.yml`),
then approve.

Keep the release branch until the version is on NuGet.org. A later pack from the tag would be a
non-public version (tags aren't in `publicReleaseRefSpec`), so the NuGet.org push needs the branch.

## Pre-release path (history)

v19 shipped one release candidate, `19.0.0-rc1`, cut from a long-lived `v19/dev` branch. Once CMS 19,
Automate 19 and Forms 19 were all stable, `v19/dev` moved straight to `19.0.0` with no further
`-rcN`, and became `main`. If a future major needs release candidates, take the same shape from a
long-lived work branch:

- A pre-release goes to MyGet and NuGet.org through the normal `release/*` pipeline path, labelled
  `-rcN`. NuGet.org lists it as a pre-release, so `dotnet add package` skips it without `--prerelease`.
- The Automate range floor is the Automate pre-release the build targets (e.g. `[20.0.0-rc1, 20.999.999)`).
  It must be listed on nuget.org, not just MyGet.
- `version.json` keeps its pre-release suffix and must not already be published (a `release/*` build packs
  exactly that version). Move to stable only when CMS, Automate and Forms are all stable on nuget.org,
  with the Automate floors, the Forms floor and `version.json` changing together in one commit.
- Leave the product dependency (`Umbraco.Forms.Core`) alone. At GA its floor moves to a stable version by
  hand: a stable package can't depend on a pre-release (NU5104).
- `nuget.config` lists nuget.org only. If a needed pre-release isn't there, stop and ask: don't add a
  feed to the shipped repo without a decision.

## Notes

- Always run from the root of the line's checkout.
- Do not add changelog generation, release manifests, or dependency cascade logic — none of that
  exists in this repo, and adding it is out of scope for this skill.
- If `Directory.Packages.props` has no matching `Umbraco.Automate*` entries for some reason, stop and
  ask the user rather than guessing.
