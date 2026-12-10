---
name: post-release-cleanup
description: Merges a released release/* branch back into its line (main, support/18.x, or support/17.x), tags the merge commit, creates the GitHub Release (marked pre-release for an -rcN version), bumps version.json for the next cycle, and deletes the release branch. Use after the release build has published the package to MyGet and NuGet.org (wait for the NuGet.org push).
allowed-tools: Bash, Read, Edit, AskUserQuestion
---

# Post-Release Cleanup (satellite)

Run this **after** the release branch's CI build has published the package: its Prerelease stage
(MyGet) and its Release stage (NuGet.org, after a manual approval in the run) both succeeded. This is
the point where a version is actually shipped, so tagging and creating the GitHub Release happen here,
not on branch push.

**Wait for NuGet.org.** The MyGet push comes first and the NuGet.org push waits for a manual approval,
which may take days. Keep the release branch until
then: a later pack from the tag would be a non-public version (tags aren't in `publicReleaseRefSpec`),
so the NuGet.org push needs the branch. Run this skill once that push is done.

## Workflow

1. **Confirm the release actually shipped.** Ask the user (AskUserQuestion) to confirm the release
   branch's build published to MyGet and NuGet.org (Prerelease and Release stages green; the
   NuGet.org push must be done). If not confirmed, stop — do not tag or merge an unpublished release.

2. **Identify the release branch and its target:**
   - `release/*` branches cut from `main` merge back into `main` (v19, stable or `-rcN`)
   - `release/*` branches cut from `support/18.x` merge back into `support/18.x` (v18)
   - `release/*` branches cut from `support/17.x` merge back into `support/17.x` (v17)
   - Never delete `main` or a `support/*` branch.

   If ambiguous, ask the user.

3. **Fetch latest state:**
   ```bash
   git fetch origin --tags
   ```

4. **Merge the release branch into its target:**
   ```bash
   git checkout main                  # or support/18.x, support/17.x
   git pull origin main                # or support/18.x, support/17.x
   git merge --no-ff origin/release/<name> -m "Merge release/<name> into <target>"   # <target> = the branch checked out above
   ```

   If git says "Already up to date", there is no merge commit to tag. Usually the `--allow-empty` step
   in `/release-management` was skipped (every v19 release branch changes nothing, so it needs
   `--allow-empty`), or the branch was already merged (for
   example on a re-run). Stop and report.

5. **Read the shipped version** from `version.json` on the merge commit (this is the released version set
   by `/release-management`, e.g. `18.0.0`, or a pre-release such as `19.0.0-rc1` on `main`).

6. **Tag the merge commit and push the tag:**
   ```bash
   git tag release-<version>
   git push origin release-<version>
   ```
   Tag naming is `release-<version>` (e.g. `release-18.0.0`, `release-17.0.0`, `release-19.0.0-rc1`)
   — matches the existing tag convention in this repo.

7. **Create the GitHub Release:**
   ```bash
   gh release create release-<version> --title "<version>" --target main --generate-notes
   ```
   Always pass `--title "<version>"`: the release title is the bare version (`19.0.1`), not the tag
   name (`release-19.0.1`), and `gh` defaults the title to the tag.
   Decision 10-12-2026: releases off `main` (v19) are marked Latest (no `--latest` flag; `19.0.0` also
   takes `--notes-file`, see below). Releases off `support/18.x` (v18) and `support/17.x` (v17) always add
   `--latest=false` (`--target support/18.x` or `--target support/17.x`): GitHub marks a new release as
   Latest by default, so without it they would displace v19 as the repo's Latest release. For a pre-release (a version with a suffix such as `-rc1`) target the line and add
   `--prerelease`; GitHub never marks a pre-release as Latest:
   ```bash
   gh release create release-19.0.0-rc1 --title "19.0.0-rc1" --target main --prerelease --generate-notes --notes-file notes.md
   ```
   Always pass `--generate-notes` (GitHub's auto-generated summary of merged PRs since the previous
   release). For a v19 pre-release or the first stable `19.0.0`, also pass `--notes-file` with a short
   intro and a `## Breaking changes` section copied from "Breaking changes for consumers" in
   the major's upgrade plan (`docs/upgrades/v<major>.md`, moved to `docs/archive/upgrades/` after its
   `X.0.0` release; v19's is `docs/archive/upgrades/v19.md`); gh puts the `--notes-file` text above the generated notes. For a
   pre-release the intro says to install with `dotnet add package Umbraco.Forms.Automate --prerelease`; for
   the stable `19.0.0` it says `dotnet add package Umbraco.Forms.Automate`. Write `notes.md` first; the
   pre-release example above shows the full command, and the stable `19.0.0` drops `--prerelease`.
   Patch and minor releases (and every release off `support/*`) stay generated-only. Never add `--prerelease` to a stable release.

8. **Push the merge commit:**
   ```bash
   git push origin main               # or support/18.x, support/17.x
   ```

9. **Bump `version.json` on the target branch** for the next cycle:
   - **Stable release:** patch-bump (e.g. `19.0.0` → `19.0.1`) so the next cycle's builds carry a
     version above the just-shipped one. (`main` is in `publicReleaseRefSpec`, so its builds pack the
     bare `version.json` version, not a `--preview.*` one.)
   - **Pre-release** (a suffix such as `-rc1`): move to the next pre-release, e.g. `19.0.0-rc1` →
     `19.0.0-rc2`. Never patch-bump a pre-release. The next `release/*` branch must carry
     a version that isn't published yet.
   - **Non-public builds.** `support/*` isn't in `publicReleaseRefSpec`, so its builds pack as
     `18.0.1--preview.<height>.g<sha>` on a stable version, or `19.0.0--rc2.preview.<height>.g<sha>`
     while a line carries an `-rcN` version (format from Umbraco.GitVersioning.Extensions; read
     `PackageVersion`, not NBGV's `NuGetPackageVersion`). The `-rcN` form sorts below every shipped
     `-rcN`, including the previous one, and doesn't satisfy a `[19.0.0-rc1, …)` floor. A `release/*` build
     packs the bare `version.json` version. Don't rely on the suffix bump to order nightlies.
   - A pre-release is tagged with its full version (e.g. `release-19.0.0-rc1`).

   Commit as:
   ```bash
   git commit -am "chore(release): Bump <branch> to <new-version> after <release-branch-name> release"
   git push origin main                # or support/18.x, support/17.x
   ```

10. **Delete the release branch, local and remote:**
    ```bash
    git branch -d release/<name>
    git push origin --delete release/<name>
    ```

11. **Report summary:**
    ```
    ✓ Merged release/2026.12.1 into main
    ✓ Tagged release-19.0.0 and pushed
    ✓ Created GitHub Release release-19.0.0 (generated notes; plus --notes-file for a v19 -rcN or 19.0.0 and --prerelease for an -rcN; --latest=false off a support/* line)
    ✓ Bumped main to 19.0.1 for next-cycle nightlies
    ✓ Deleted release/2026.12.1 (local + remote)
    ```

## Notes

- Always run from repository root.
- This is a light version of the core Umbraco.Automate `post-release-cleanup` skill — no changelog
  files, no release manifest, no multi-product tag scanning (single product, one `version.json`).
- Do not tag or create a release for a branch whose package was not actually published.
- If no `release/*` branch matches, or the merge conflicts, stop and report — do not force-resolve
  conflicts silently.
