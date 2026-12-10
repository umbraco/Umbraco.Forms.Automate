---
name: post-release-cleanup
description: Merges a released release/* branch back into its line (`support/17.x`), tags the merge commit, creates the GitHub Release, bumps version.json for next-cycle nightlies, and deletes the release branch. Use after the release build has published the package to MyGet and NuGet.org.
allowed-tools: Bash, Read, Edit, AskUserQuestion
---

# Post-Release Cleanup (satellite)

Run this **after** the release branch's CI build has published the package: its Prerelease stage
(MyGet) and its Release stage (NuGet.org, after a manual approval in the run) both succeeded. This is
the point where a version is actually shipped, so tagging and creating the GitHub Release happen here,
not on branch push.

## Workflow

1. **Confirm the release actually shipped.** Ask the user (AskUserQuestion) to confirm the release
   branch's build published to MyGet and NuGet.org (Prerelease and Release stages green). If not
   confirmed, stop — do not tag or merge an unpublished release.

2. **Identify the release branch and its target:**
   - `release/*` branches cut from `support/17.x` merge back into `support/17.x` (v17)

   This copy handles only `support/17.x`. A v19 release is cleaned up from `main`'s own checkout, and a v18 release from the `support/18.x` checkout. If the release branch was cut from another line, stop and ask the user.

3. **Fetch latest state:**
   ```bash
   git fetch origin --tags
   ```

4. **Merge the release branch into its target:**
   ```bash
   git checkout support/17.x
   git pull origin support/17.x
   git merge --no-ff origin/release/<name> -m "Merge release/<name> into <target>"   # <target> = the branch checked out above
   ```

5. **Read the shipped version** from `version.json` on the merge commit (this is the stable version set
   by `/release-management`, e.g. `17.0.0`).

6. **Tag the merge commit and push the tag:**
   ```bash
   git tag release-<version>
   git push origin release-<version>
   ```
   Tag naming is `release-<version>` (e.g. `release-17.0.0`, `release-17.0.1`) — matches the existing
   tag convention in this repo.

7. **Create the GitHub Release:**
   ```bash
   gh release create release-<version> --title "<version>" --target support/17.x --latest=false --generate-notes
   ```
   Always pass `--title "<version>"`: the release title is the bare version (`17.0.5`), not the tag
   name (`release-17.0.5`), and `gh` defaults the title to the tag.
   Decision 10-12-2026: releases off `support/17.x` always add `--latest=false` (`--target support/17.x`), so they never displace v19 as the repo's Latest release. Use `--generate-notes` — GitHub's auto-generated
   summary of merged PRs since the previous release. Do not hand-write release notes.

8. **Push the merge commit:**
   ```bash
   git push origin support/17.x
   ```

9. **Patch-bump `version.json` on the target branch** so nightly `--preview.*` builds sort above the
   just-shipped stable version (e.g. `17.0.4` → `17.0.5`). Commit as:
   ```bash
   git commit -am "chore(release): Bump <branch> to <new-version> after <release-branch-name> release"
   git push origin support/17.x
   ```

10. **Delete the release branch, local and remote:**
    ```bash
    git branch -d release/<name>
    git push origin --delete release/<name>
    ```

11. **Report summary:**
    ```
    ✓ Merged release/2026.07.3 into support/17.x
    ✓ Tagged release-17.0.4 and pushed
    ✓ Created GitHub Release release-17.0.4 (auto-generated notes)
    ✓ Bumped support/17.x to 17.0.5 for next-cycle nightlies
    ✓ Deleted release/2026.07.3 (local + remote)
    ```

## Notes

- Always run from repository root.
- This is a light version of the core Umbraco.Automate `post-release-cleanup` skill — no changelog
  files, no release manifest, no multi-product tag scanning (single product, one `version.json`).
- Do not tag or create a release for a branch whose package was not actually published.
- If no `release/*` branch matches, or the merge conflicts, stop and report — do not force-resolve
  conflicts silently.
