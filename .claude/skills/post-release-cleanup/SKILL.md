---
name: post-release-cleanup
description: Merges a released release/* branch back into its line (main, support/18.x, or support/17.x), tags the merge commit, creates the GitHub Release (titled with the bare version; marked pre-release for an -rcN version), bumps version.json for the next cycle, and deletes the release branch. Use after the release build has published the package to MyGet and NuGet.org.
allowed-tools: Bash, Read, Edit, AskUserQuestion
---

# Post-Release Cleanup (satellite)

Run this **after** the release branch's CI build has published the package: its Prerelease stage
(MyGet) and its Release stage (NuGet.org, after a manual approval in the run) both succeeded. This is
the point where a version is actually shipped, so tagging and creating the GitHub Release happen here,
not on branch push. The NuGet.org approval can take days: keep the release branch until then (see
`/release-management`, "Approval and re-runs").

This skill is the same on `main`, `support/18.x` and `support/17.x`, and the same in all six
Umbraco.*.Automate satellites apart from the product names. Change it on every branch, in every
satellite, together.

## Steps

1. **Confirm the release actually shipped.** Ask the user (AskUserQuestion) to confirm the release
   branch's build published to MyGet and NuGet.org (Prerelease and Release stages green). If not
   confirmed, stop — do not tag or merge an unpublished release.

2. **Identify the release branch and its target:**
   - `release/*` branches cut from `main` merge back into `main` (v19)
   - `release/*` branches cut from `support/18.x` merge back into `support/18.x` (v18)
   - `release/*` branches cut from `support/17.x` merge back into `support/17.x` (v17)
   - Never delete `main` or a `support/*` branch.

   If ambiguous, ask the user.

   Steps 4-10 need the target branch checked out. For `main`, use the main checkout. For a support
   line, use its worktree (`.claude/worktrees/support-18.x`, `.claude/worktrees/support-17.x`), or a
   temporary one if none exists (`git worktree add <tmp> support/18.x`, removed afterwards with
   `git worktree remove <tmp>`). Git refuses `git checkout support/18.x` when another worktree already
   has it checked out. Before step 4, check that `git branch --show-current` prints the target branch:
   a support worktree may be on a fix branch, and the merge and tag would land on the wrong branch.

3. **Fetch latest state:**
   ```bash
   git fetch origin --tags
   ```

4. **Merge the release branch into its target:**
   ```bash
   git checkout main                  # or the support line's worktree, see step 2
   git pull origin main                # or support/18.x, support/17.x
   git merge --no-ff origin/release/<name> -m "Merge release/<name> into <target>"   # <target> = the branch checked out above
   ```

   If git says "Already up to date", there is no merge commit to tag. Usually the `--allow-empty` step
   in `/release-management` was skipped (an empty diff), or the branch was already merged (for
   example on a re-run). Stop and report.

5. **Read the shipped version** from `version.json` on the merge commit (this is the released version
   set by `/release-management`, e.g. `19.0.1` or `18.1.0`, or a pre-release such as `20.0.0-rc1` if a
   future major ships release candidates).

6. **Tag the merge commit and push the tag:**
   ```bash
   git tag release-<version>
   git push origin release-<version>
   ```
   Tag naming is `release-<version>` (e.g. `release-19.0.0`, `release-18.0.0`, `release-17.0.0`; the
   one v19 candidate was `release-19.0.0-rc1`) — matches the existing tag convention in this repo.

7. **Create the GitHub Release.** The pipeline creates no GitHub Release itself, so this step is manual:
   ```bash
   gh release create release-<version> --title "<version>" --target main --generate-notes
   ```
   Always pass `--title "<version>"`: the release title is the bare version (`19.0.1`), not the tag
   name (`release-19.0.1`), and `gh` defaults the title to the tag.

   For a release off `support/18.x` or `support/17.x`, add `--latest=false`: GitHub marks a new
   release as Latest by default, so without it a v18 or v17 release would replace v19 as the repo's
   Latest release:
   ```bash
   gh release create release-18.0.1 --title "18.0.1" --target support/18.x --latest=false --generate-notes
   ```
   For a pre-release (a version with a suffix such as `-rc1`, only if a future major ships release
   candidates) target the line and add `--prerelease`; GitHub never marks a pre-release as Latest.
   Never add `--prerelease` to a stable release.

   Always pass `--generate-notes` (GitHub's auto-generated summary of merged PRs since the previous
   release). Patch and minor releases stay generated-only. For a pre-release or the first stable
   `X.0.0` of a major, also pass `--notes-file` with a short intro and a `## Breaking changes` section
   copied from "Breaking changes for consumers" in the major's upgrade plan (`docs/upgrades/v<X>.md`,
   or `docs/archive/upgrades/v<X>.md` once archived); gh puts the `--notes-file` text above the
   generated notes. For `X.0.0`, also pass `--notes-start-tag` with the previous major's newest release
   tag, so the generated notes cover everything since then and don't start from the last `-rcN`. The
   notes are public: show `notes.md` to the user and wait for their approval before running:
   ```bash
   gh release create release-20.0.0 --title "20.0.0" --target main --generate-notes --notes-file notes.md \
     --notes-start-tag release-19.<newest>
   ```

8. **Push the merge commit:**
   ```bash
   git push origin main               # or support/18.x, support/17.x
   ```

9. **Bump `version.json` on the target branch** for the next cycle:
   - **Stable release:** patch-bump (e.g. `19.0.0` → `19.0.1`, `18.1.0` → `18.1.1`) so the next
     cycle's builds carry a version above the just-shipped one. (`main` is in `publicReleaseRefSpec`,
     so its builds pack the bare `version.json` version, not a `--preview.*` one. `support/*` isn't,
     so its builds pack as `18.0.1--preview.<height>.g<sha>`; read `PackageVersion`, not NBGV's
     `NuGetPackageVersion`.)
   - **Pre-release** (a suffix such as `-rc1`, only if a future major ships release candidates): move
     to the next pre-release (`20.0.0-rc1` → `20.0.0-rc2`), never patch-bump one: the next `release/*`
     branch must carry a version that isn't published yet.

   Commit as:
   ```bash
   git commit -am "chore(release): Bump <branch> to <new-version> after <release-branch-name> release"
   git push origin main                # or support/18.x, support/17.x
   ```

10. **Delete the release branch, local and remote:**
    ```bash
    git branch -d release/<name>       # same checkout as step 4; then remove any temporary worktree
    git push origin --delete release/<name>
    ```

11. **Report summary:**
    ```
    ✓ Merged release/2026.07.3 into main
    ✓ Tagged release-19.0.1 and pushed
    ✓ Created GitHub Release 19.0.1 (generated notes; --latest=false off a support branch)
    ✓ Bumped main to 19.0.2 for next-cycle nightlies
    ✓ Deleted release/2026.07.3 (local + remote)
    ```

## Notes

- Always run from the root of the line's checkout.
- This is a light version of the core Umbraco.Automate `post-release-cleanup` skill — no changelog
  files, no release manifest, no multi-product tag scanning (single product, one `version.json`).
- Do not tag or create a release for a branch whose package was not actually published.
- If no `release/*` branch matches, or the merge conflicts, stop and report — do not force-resolve
  conflicts silently.
