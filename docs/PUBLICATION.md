# Publication and contribution boundaries

## License scope

MIT covers original contributions in this repository. Game files and extracted resources are not included or relicensed. Third-party code requires its own license review and attribution before inclusion. Do not redistribute a game-specific recognition model merely because its weights were generated locally.

## Allowed tracked content

Original code, engineering documentation, and clearly synthetic test fixtures. Private package paths must be provided through ignored local configuration. Public examples use invented identities and data.

Excluded from Git and releases: original games and containers, full extracted tables or scripts, meshes and animations, textures and screenshots, capture recordings, memory dumps and address snapshots, credentials, per-machine settings, and real player session data. The ignore file is a guard, not proof of a clean publication.

## Before each commit and release

1. Check the current branch, working tree, index, and remote identity.
2. Stage only named paths belonging to the approved change.
3. Inspect git diff --cached --stat, git diff --cached, and git ls-files. Check text for credentials and accidental data exports; check binary or large files individually.
4. Run git diff --cached --check and the meaningful tests for changed behavior. For a documentation-only bootstrap, verify local links, license presence, and consistent pending-review claims.
5. Inspect the actual release directory or archive against the allowed scope. Never package the entire working directory.
6. Push only the intended branch after authorization. Read its remote SHA and record whether it equals or contains the intended commit.

Do not use git add . or force-add an ignored game asset as a shortcut.

## Recovery

A clone restores the files on the selected published branch. The integrated work branch contains build instructions, application source and synthetic fixtures. Local research packages and session settings need a separately configured recovery procedure; none is established. Future extracted-package import instructions must declare required package schemas, hashes, and compatible game versions without embedding private data.

## Feedback

Provide synthetic reproduction steps where possible. Do not attach extracted game files, personal session captures, or credentials to public issues.
