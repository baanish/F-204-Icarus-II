# Releasing F-204 Icarus II

Releases come from [baanish/F-204-Icarus-II](https://github.com/baanish/F-204-Icarus-II). Build locally with Unity and the purchased game's assemblies, following [BUILD.md](../BUILD.md). Only `Publish-Release.ps1` publishes anything, and only when you run it.

## Package a release

Set the same numeric version in `src/Icarus/IcarusPlugin.cs`, `src/Icarus/Icarus.csproj`, `unity/Assets/Blueprinter/Mods/icarus/modinfo.json` and the first entry of `CHANGELOG.md`. Commit the release source, including the pinned exports. Close the Unity editor for this checkout.

To package from a worktree, first run `pwsh -NoProfile -File tools/Link-WorktreeAssets.ps1`, which links the game import `ICARUS_GAME_IMPORT` names, and provide the ignored `tools/local-paths.json` described in BUILD.md. Each checkout writes its own `build/` and `.cache/release/`.

Package the release from the checkout that built its skin. That checkout has the texture sources the packager checks and the skin bake the livery kit needs. The kit reads `.cache/review/wave2/p9b/02/skin.blend` from the bake that matches the release's pinned exports and maps.

If the UV layout changed, export the geometry before running `tools/Rebuild-Skin.ps1` so the exported atlas matches the new bake. Follow the export and compose order in [the skin build guide](../art/textures/README.md). Commit the rebuilt `art/textures/gate.json` with the skin changes before packaging.

### Texture sources

Only a release that changed the texture sources attaches them. `tools/texture-sources-release.txt` names the release that has the current ones, and this fetches them into a clean checkout:

```powershell
pwsh -NoProfile -File tools/Fetch-TextureSources.ps1
```

When the sources change:

1. Pin them with `pwsh -NoProfile -File tools/Build-TextureSources.ps1 -WriteManifest`.
2. In the version bump, set `tools/texture-sources-release.txt` to the new version and update the texture source link in `README.md`.

The packager then attaches `Icarus-v<version>-texture-sources.zip`. Until that release is published, a clean checkout can't fetch the new sources. Every other release leaves the file alone. The packager stops if the pins differ from the named release's, or if the files on disk differ from their pins.

### Build the package

The packager compares tracked files before and after the build. It allows changes only to regenerated prefabs. On different hardware, Unity can change the last digits of floating-point values in joined control surface meshes and fail that check. If this happens, build on the hardware that produced the committed meshes, or review and commit the regenerated meshes as a separate change before packaging again.

```powershell
pwsh -NoProfile -File tools/Package-Release.ps1
```

The command refuses to run while any tracked file is modified or any untracked file exists. It checks the versions, export manifest and texture sources, then runs the offline release tests. It builds both mod payloads with `tools/Build-Icarus.ps1`, checks the texture sources with `tools/Build-TextureSources.ps1` and builds the livery kit with `tools/Build-LiveryKit.ps1`. The tracked build inputs come from the release commit. Text hashes normalize CRLF line endings before comparing. To change an existing CRLF file with Python, use `read_bytes` and `write_bytes` so its line endings survive.

The final line must say `RELEASE PASS`. Outputs are under `.cache/release/v<version>-<UTC time>/`:

| File | Purpose |
| --- | --- |
| `Icarus-v<version>-nomm.zip` | Flat payload. NOMM supplies the install folder. |
| `Icarus-v<version>-plugin-only.zip` | Manual install. Unzip it beside `NuclearOption.exe`, and its entries land in `BepInEx/plugins/baanish.icarus/`. |
| `Icarus-v<version>-texture-sources.zip` | Only when [the sources changed](#texture-sources). The generated images and arrays under `art/textures/generated/`, for rebuilding the skin. Installing and playing do not need it. |
| `icarus_livery_kit_<version>.zip` | The paint model, templates, example liveries and builder described in the [livery kit guide](livery-kit/README.md). |
| `SHA256SUMS.txt` | SHA-256 hashes of the ZIPs above. |

The NOMM and plugin-only archives contain exactly `Icarus.dll`, `icarus_<version>.nobp`, `meta.json`, `README.md`, `LICENSE`, `audio/CREDITS.md` and `fonts/OFL.txt`. The DLL and bundle stay together when NOMM enables or disables the mod. Entries are sorted and carry the release commit's date in UTC, so identical payloads from one commit produce byte-identical archives, and a mod updated by hand gets a DLL with a new date. The texture-sources archive holds every file `art/textures/texture-sources.json` pins, at its repository path, plus a copy of that manifest; `tools/Fetch-TextureSources.ps1` unpacks it.

The output directory also holds `RELEASE-NOTES.md` (the text of the GitHub release page), `game-version.txt` and staging copies of `meta.json` and `README.md`. Do not upload these separately. The packager takes `artifact.gameVersion` in `meta.json` and the game version in the release notes from `game-version.txt`.

`meta.json` identifies the mod as `baanish.icarus`, records the full source commit and the hashes of the DLL and bundle actually shipped, and declares Blueprinter `com.nikkorap.blueprinter`, minimum `2.2.0`, in `artifact.dependencies`. Blueprinter and BepInEx are separate prerequisites and are never bundled. It holds no absolute paths and no enabled state.

Options:

- `-NotesFile <markdown-file>` adds release-specific changes to the notes.
- `-CheckOnly` checks the tree, versions, credits and exports without building.
- `-GameDir <folder>` builds against that Nuclear Option install instead of the one found in your Steam libraries or `NUCLEAR_OPTION_DIR`.
- `-AllowDirty` permits an uncommitted local rehearsal. Archive names and the output directory carry `-LOCAL`, and `meta.json` records `local: true`. `sourceCommit` then identifies the base commit, not all payload changes. Version disagreement and build failures still stop packaging. These outputs cannot be published.
- `-SkipBuild -AllowDirty` reuses this checkout's `build/Icarus.dll`, `build/icarus_<version>.nobp` and `build/game-version.txt` after checking their hashes against `build/SHA256SUMS.txt`. The reused build must be a release build, made without `-Dev`; the packager stops at once on a dev build. It still builds the livery kit, which runs Blender if the paint model is uncached. Publishable packages always require a fresh build.

## Packaging is reproducible, Unity builds are not

Packaging the same built artifacts twice produces byte-identical ZIPs. To check this, build once, then run `pwsh -NoProfile -File tools/Package-Release.ps1 -AllowDirty -SkipBuild` twice and compare the ZIP hashes printed by both runs.

Full Unity rebuilds are not byte-reproducible: authoring regenerates prefab object identifiers, which changes the `.nobp` bytes. A release records its source commit and the hashes of the binaries it actually ships. The sorted entries and commit timestamps guarantee reproducible packaging of those binaries, not reproducible Unity authoring.

## Verify a package

Verify a release without Unity. The roundel scan needs stock roundels from the local game asset export or recorded painted-output hashes from `faction_marks.py`.

```powershell
pwsh -NoProfile -File tools/Verify-Release.ps1 -Directory <package-directory> -Tag v0.4.0
```

For `-LOCAL` outputs, add `-AllowLocal` and keep the numeric tag. Verification checks checksums, exact paths, that the mod files carry the source commit's date (so the checkout needs that commit), entry order, paired payloads, credits, dependency metadata and the embedded commit. It checks the game version in `meta.json` and the release notes against `game-version.txt`. It checks any attached texture sources against their manifest and checks the livery kit's versioned folder, file list and timestamps. Packages of v0.6.2 and earlier also list `RELEASE-NOTES.md` in `SHA256SUMS.txt` and fail here as an unexpected checksum; verify them with the scripts at their own tag.

## Publish after owner approval

Keep releases as prereleases until multiplayer is tested on two PCs. Packaging checks do not establish gameplay or multiplayer compatibility.

Push the reviewed source and tag that exact commit `v<version>`. The repository must be public with matching unobfuscated source before publication. To release ahead of making the repository public, add `-AllowPrivate`; the release stays out of NOMM's reach until the repository goes public. Then, after the owner authorizes publishing:

```powershell
pwsh -NoProfile -File tools/Publish-Release.ps1 -Directory <package-directory> -Tag v0.4.0
```

The publisher verifies local assets, checks that the existing remote tag matches `meta.json`'s source commit, creates a draft prerelease, and uploads the NOMM ZIP first, then the plugin-only ZIP, any texture-sources ZIP, the livery kit ZIP and `SHA256SUMS.txt`. It checks every uploaded size and SHA-256 digest and the full returned asset order before publishing. Asset names sort with the NOMM ZIP first for catalog discovery. A failed upload or draft check leaves the draft unpublished for inspection.

After publication it verifies the returned tag, URL, prerelease flag, asset order and digests, then downloads the NOMM ZIP and compares its hash. It never creates tags or pushes source. NOMM catalog registration is a separate first-release task.
