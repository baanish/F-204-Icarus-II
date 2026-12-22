# Building the F-204 Icarus II

The mod is two files that work only as a pair: `Icarus.dll`, the BepInEx plugin built from `src/Icarus`, and `icarus_<version>.nobp`, the Blueprinter bundle built by the Unity project in `unity/`. The bundle is authored from the mesh exports in `art/export`, so you don't need Blender unless you change the model.

The build has only been run on the developer's machine. If a step fails on yours, open an issue with the step and the error.

## What you need

- Windows, PowerShell 7, Git and [Git LFS](https://git-lfs.com/). The textures are stored in Git LFS, so a clone without it holds small pointer files instead of images.
- The .NET SDK (8 or later).
- Python 3.10 or later, available as `python`. The build and the public file check need NumPy, Pillow and SciPy. Install them with `python -m pip install numpy pillow scipy`.
- Unity Editor **6000.3.28f1**.
- A purchased copy of Nuclear Option with BepInEx 5 installed in it. The build reads the game's assemblies and BepInEx's from there and records the version its main menu shows in `build/game-version.txt`. The build finds the game in your Steam libraries. If it can't, pass `-GameDir <folder>` to `tools/Build-Icarus.ps1` or `tools/Package-Release.ps1`, or set `NUCLEAR_OPTION_DIR` to the game folder.
- An export of your game install from **AssetRipper 2.0.0** (Script Content Level **Level 1**, Script Export Format **Decompilation**). The repository holds no game assets; the build clones the FS-12 Revoker and other stock settings from your local import.

## Get the textures (once per clone)

Download the Git LFS files, then check that every export matches its pinned hash:

```powershell
git lfs install
git lfs pull
python tools/export_manifest.py
```

If the check reports files that differ right after cloning, the LFS download is incomplete, so run `git lfs pull` again. Don't regenerate the manifest to make it pass.

The build reads only the committed exports and shipped maps. The generated images the skin maps are composed from are not in git; only [rebuilding the skin](#rebuild-the-skin) needs them.

## Prepare the Unity project

When the game version changes, repeat steps 2 through 4 with a fresh asset export from the same game folder.

1. Open the `unity` folder in Unity Hub and let Unity restore its packages. Blueprinter Editor is pinned to commit `9a4a8e509480cbcde901a577985d5e9cbc570d91` in `unity/Packages/manifest.json`.
2. Open **Blueprinter > Project Setup** and enter the version of the game you build against.
3. Choose **Import Game Assemblies** and select your `NuclearOption.exe`. Let Unity finish compiling and reload.
4. Import the game assets from your AssetRipper export's `ExportedProject/Assets` folder through Blueprinter's importer. They land in `Assets/Blueprinter/_donotship`, where the build looks stock assets up by path.
5. Import **TMP Essentials** when Unity asks.
6. Close Unity. The build runs it in batch mode and refuses while an editor has the project open.

Worktrees share one import instead of repeating these steps. Set the user environment variable `ICARUS_GAME_IMPORT` to the folder that holds the imported `unity` folder, then run `pwsh -NoProfile -File tools/Link-WorktreeAssets.ps1` in each worktree. Pass `-Main <checkout>` to link to another checkout's import, and run it with `-Unlink` before you remove the worktree. Copy the game's `build-hash.txt` beside that `unity` folder when you import: the build stops if it differs from the installed game's, and says the version was not checked if there is none.

Imported game assets, assemblies and Unity caches stay local and are ignored by git. Never commit them; the pre-commit hook (`tools/Check-Public.ps1`) rejects them.

Enable the hooks in each fresh clone, then check every tracked working-tree file before publication:

```powershell
git config core.hooksPath .githooks
pwsh -NoProfile -File tools/Check-Public.ps1 -All
```

The hook checks staged blobs. `-All` checks tracked files and untracked, non-ignored files as they are on disk. Both resolve Git LFS pointers, check binary metadata and verify export hashes. Every image also goes through `art/textures/faction_marks.py check-clean`: none may be a stock roundel or a livery painted with one (by hash), and no livery map may show a roundel where the build paints one (by its correlation with the roundel, which needs the asset export). To also catch your own account name, email and machine names, list them in the gitignored `tools/public-check-terms.json` as `{"terms": [...]}`. Each is matched as a whole word, and the names never appear in the tracked checker. Without that file, only the generic path and ID rules run. These checks cover the current tree, not Git history.

Texture provenance records store paths relative to the repository root, and the tools that read them resolve those paths from that root whatever the working directory. After importing older records, run `python tools/Make-TextureRecordsPortable.py` to convert their paths and update the metadata hashes that depend on them. Running it again changes no files. It leaves external image-generation identifiers and native image hashes in place as provenance.

Test mission generation reads `ICARUS_MISSION_TEMPLATES`, or `mission_templates` in the ignored `tools/local-paths.json`, for the test framework's mission templates folder. Relative template paths resolve from this repository's root. The bare-metal report cites installed game source by assembly and filename, without a local checkout path.

## Point the build at your asset export (once)

The liveries carry the game's own PALA and BDF roundels, which are the game's art and so are not in this repository. The maps in `art/export/textures` are complete except for the roundels; the build paints them in from your AssetRipper export. Copy `tools/local-paths.example.json` to `tools/local-paths.json` (git ignores it) and set `game_export` to the export's `Assets` folder, the one holding `Texture2D`. The build reads `Texture2D/PALA_roundel.png` and `Texture2D/BDF_roundel.png` from there.

`python art/textures/faction_marks.py` does the painting: it places each roundel where `art/textures/faction_marks.json` says, on the maps in `art/export/textures`, and writes the results to `unity/Assets/Blueprinter/Mods/icarus/Liveries/`, where git ignores them, with their hashes in `.cache/faction-marks/marks.json`. `tools/Build-Icarus.ps1` and `tools/Rebuild-Skin.ps1` run it for you. Without the export it stops with one line that names the missing file and the setting, and the build stops with it: there is no build without roundels.

## Build

From the repository root:

```powershell
pwsh -NoProfile -File tools/Build-Icarus.ps1
```

Pass `-Dev` to include the diagnostics and tuning settings. Release packages are built without `-Dev`, and the test scenarios under `tests/scenarios` require a dev build.

It checks every export against `art/export-manifest.json`, paints the faction roundels onto the liveries and checks that each carries them, builds the plugin, copies it and BepInEx's assemblies into the Unity project, authors the aircraft from the pinned exports on the Revoker, checks the result against the authoring checklist (A1 to A21: the donor strip, stations, gear, cockpit, audio, structure and icons, one `[Icarus] check` line each in the Unity log), and builds the bundle. The last line is the verdict, `B0 PASS: build/icarus_<version>.nobp ...` or `B0 FAIL: <why>`. Unity's logs stay in `build/logs`. Pass `-UnityPath <Unity.exe>` if it can't find Unity 6000.3.28f1.

The build rewrites the authored assets under `unity/Assets/Blueprinter/Mods/icarus`; Unity regenerates their object IDs.

## Install your build

To package your build as reproducible release archives, or to publish it, see [RELEASE.md](docs/RELEASE.md).

Close the game. If you're upgrading, remove the old `icarus_<version>.nobp` from anywhere under `BepInEx/plugins`. Keep `BepInEx/config/baanish.icarus.cfg`.

Copy `build/Icarus.dll` and `build/icarus_<version>.nobp` into `BepInEx/plugins/baanish.icarus/` in the game folder. Replace `Icarus.dll` if prompted. Blueprinter 2.2.0 or later must be installed and enabled; 2.2.0 is the version the current build is tested with. `BepInEx/LogOutput.log` names the version on load: `F-204 Icarus II <version> (baanish.icarus)`.

In a dev build, the flight-model knobs live in `BepInEx/config/baanish.icarus.cfg` under `[Tuning.*]`. A value below 0 is the shipped value; saving the file applies the rest to every Icarus in flight. While another player is connected, every knob reads its shipped value.

## Change the model

The model is generated by `art/blender/build_icarus.py` in Blender 5.2. From the repository root:

Before rebuilding, copy `tools/local-paths.example.json` to `tools/local-paths.json` and set `game_export` to your AssetRipper `Assets` folder. The light check raycasts the stock tip stores, the tip tanks and every lens over 0 to 110 degrees outboard and 90 degrees above and below horizontal, at one-degree intervals. It requires zero blocked directions across each wing's upper and lower lenses, except with the stores in `art/blender/nav_visibility.py` LIGHT_BLOCKERS (the 20 mm gun pod and the tip tank), which hide the wingtip lights. This checks geometric visibility, not the light intensities required by FAR 25.1389. Run `tools/review_navlights.py` through `tools/Run-Blender.ps1`, with `-- after`, to write the measurements and six lit views under `.cache/review/share/navlights/`.

1. `pwsh -NoProfile -File tools/Run-Blender.ps1 --background --factory-startup --python-exit-code 1 --python tools/export_blockout.py` rebuilds the aircraft and writes `art/export`. `tools/Run-Blender.ps1` runs the Blender named by `ICARUS_BLENDER`, else `blender` on your PATH. The rebuild and the diagram, icon and store checks after it also need NumPy, SciPy and Pillow in your Python, and the store checks need UnityPy.
2. `python tools/export_manifest.py --write` pins the new exports. Review and commit the manifest with the changed source and exports, then build.
3. When the outline or the damageable parts change, `python tools/status_diagram.py` redraws the damage diagram and the tac screen's front profile into `unity/Assets/Blueprinter/Mods/icarus/Diagram` and `art/diagram.json`.
4. When the outline changes, `python tools/map_icon.py` redraws the icon the map and the plane select screen show into `unity/Assets/Blueprinter/Mods/icarus/Icons`, with a sheet beside stock jets in `.cache/review/share/icons`.

## Rebuild the skin

The skin maps are composed from generated images and arrays that are not in git. The release named in `tools/texture-sources-release.txt` has them as `Icarus-v<version>-texture-sources.zip`. Fetch that ZIP before rebuilding the skin:

```powershell
pwsh -NoProfile -File tools/Fetch-TextureSources.ps1
```

It checks every file against its SHA-256 in `art/textures/texture-sources.json` and unpacks it into `art/textures/generated/`, where git ignores it. `-Version <x.y.z>` fetches another release's ZIP, `-Url <https URL>` a mirror and `-Zip <file>` a local copy. Without the sources, `tools/Rebuild-Skin.ps1` and the texture tools stop and name this command. The prompts and generation records stay in git beside where each image unpacks. The rebuild itself is described in [art/textures/README.md](art/textures/README.md).

After adding or removing source images or arrays, `pwsh -NoProfile -File tools/Build-TextureSources.ps1 -WriteManifest` pins them, and `tools/Build-TextureSources.ps1` builds the ZIP under `.cache/texture-sources/`. A release attaches it only when the sources changed (see [docs/RELEASE.md](docs/RELEASE.md#texture-sources)). Before pinning new files, `python tools/compact_texture_sources.py --include-signed` (needs `pip install pyoxipng`) recompresses them losslessly, checks that every file decodes to the same pixels or arrays, and carries the new hashes through the records. It never rewrites a prompt or context pack, and a re-encoded image loses its C2PA content credentials. Then run `tools/Rebuild-Skin.ps1 -Part python` to refresh the gate.
