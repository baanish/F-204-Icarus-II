# Build-Icarus.ps1
#
# Builds the Icarus runtime DLL and the Blueprinter bundle. Passes only when the pinned exports match
# art/export-manifest.json, dotnet builds src/Icarus, Unity exits 0 with exactly one "[Icarus] Build complete: <nobp>"
# line, every authoring check A1 to A23 except the retired A20 logged PASS, no "[Icarus] Captured build error" line, and the .nobp and DLL are
# newer than this run's start. Then copies them to build/ with SHA256SUMS.txt. Every Unity log stays in build/logs.
# The last line is always the verdict: "B0 PASS: ..." or "B0 FAIL: ...".
#
# Unity authors the aircraft first (IcarusAuthor.Author) from the export in art/export, which
# tools/export_blockout.py writes and tools/export_manifest.py --write pins.
#
#   pwsh -NoProfile -File tools/Build-Icarus.ps1
#   pwsh -NoProfile -File tools/Build-Icarus.ps1 -UnityPath <Unity.exe>
#   pwsh -NoProfile -File tools/Build-Icarus.ps1 -GameDir <Nuclear Option folder>

param(
    [string]$ExecuteMethod = 'Icarus.Editor.IcarusBuild.Build',
    [string]$UnityPath,
    [string]$GameDir,
    [switch]$Dev
)

$ErrorActionPreference = 'Stop'
$buildKind = if ($Dev) { 'dev' } else { 'release' }
# One build at a time machine-wide: the Unity project, the export folder and build/ are shared. A build that dies leaves
# the mutex abandoned, which the next one takes.
$buildLock = [System.Threading.Mutex]::new($false, 'Global\IcarusBuild')
try { [void]$buildLock.WaitOne() }
catch {
    $e = $_.Exception
    while ($e -and $e -isnot [System.Threading.AbandonedMutexException]) { $e = $e.InnerException }
    if (-not $e) { throw }
}
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repo 'unity'
$build = Join-Path $repo 'build'
$logs = Join-Path $build 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$runStart = [DateTime]::UtcNow
$clock = [Diagnostics.Stopwatch]::StartNew()
$deadline = [TimeSpan]::FromMinutes(30)
$licenseFailure = 'No valid Unity Editor license found'
$maxLicenseRetries = 3
$checks = (1..19 + 21..24) | ForEach-Object { "A$_" }  # A20 (section inertia) was retired with the boxes

function Fail([string]$why) {
    Write-Output "B0 FAIL: $why ($buildKind build, $([int]$clock.Elapsed.TotalSeconds) s)"
    exit 1
}

if (-not (Test-Path -LiteralPath (Join-Path $repo 'art/export/blockout.json'))) {
    Fail 'no export in art/export; run tools/export_blockout.py in Blender'
}
& python (Join-Path $repo 'tools/export_manifest.py')
if ($LASTEXITCODE -ne 0) { Fail 'exports do not match art/export-manifest.json' }
# The liveries Unity builds carry the game's faction roundels, painted from the local asset export onto the logo-free
# maps in art/export/textures; without the export this stops here with the one line that names it.
$marks = @(& python (Join-Path $repo 'art/textures/faction_marks.py') 2>&1)
if ($LASTEXITCODE -ne 0) { Fail (($marks | Select-Object -Last 1) -replace '^FACTION MARKS FAIL: ', 'faction roundels: ') }
$marks = @(& python (Join-Path $repo 'art/textures/faction_marks.py') verify-marked 2>&1)
if ($LASTEXITCODE -ne 0) { Fail "faction roundels: $(@($marks | Where-Object { "$_" -match '^FACTION MARKS FAIL' })[0])" }

# The plugin and the bundle ship as a pair, so they carry one version.
$csproj = Join-Path $repo 'src/Icarus/Icarus.csproj'
$dllVersion = ([xml](Get-Content -Raw -LiteralPath $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$modVersion = (Get-Content -Raw -LiteralPath (Join-Path $project 'Assets/Blueprinter/Mods/icarus/modinfo.json') | ConvertFrom-Json).version
if ($dllVersion -ne $modVersion) { Fail "src/Icarus is version $dllVersion but modinfo.json is $modVersion" }

# Staged outside build/ until Unity succeeds, so a failed build never leaves a DLL beside an older bundle there.
# The game folder: -GameDir, else NUCLEAR_OPTION_DIR, else the Steam library that holds Nuclear Option.
function Find-GameDir {
    if ($GameDir) { return $GameDir }
    if ($env:NUCLEAR_OPTION_DIR) { return $env:NUCLEAR_OPTION_DIR }
    $steam = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { return $null }
    $libraries = @($steam)
    $vdf = Join-Path $steam 'steamapps/libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        $libraries += [regex]::Matches((Get-Content -LiteralPath $vdf -Raw), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value.Replace('\\', '\') }
    }
    $libraries | ForEach-Object { Join-Path $_ 'steamapps/common/Nuclear Option' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
$gameDir = Find-GameDir
if (-not $gameDir) { Fail 'Nuclear Option not found in any Steam library; pass -GameDir or set NUCLEAR_OPTION_DIR to its folder' }
if (-not (Test-Path -LiteralPath $gameDir -PathType Container)) { Fail "no Nuclear Option folder at $gameDir" }
$gameDir = (Resolve-Path -LiteralPath $gameDir).Path
# The build records the version the main menu shows ("Early Access Version 0.35.1", text in a level scene file). The
# player settings version can lag it: 0.35.1 still reads 0.35 there.
$data = Join-Path $gameDir 'NuclearOption_Data'
$menuVersions = @(Get-ChildItem -LiteralPath $data -File -ErrorAction SilentlyContinue | Where-Object Name -Match '^level\d+$' |
    ForEach-Object { [regex]::Matches([IO.File]::ReadAllText($_.FullName, [Text.Encoding]::Latin1), 'Early Access Version (0\.\d+(?:\.\d+)?)(?![\d.])') } |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
if ($menuVersions.Count -ne 1) {
    Fail "expected one main menu version in $data/level*, found $(if ($menuVersions) { $menuVersions -join ', ' } else { 'none' })"
}
$gameVersion = $menuVersions[0]
$env:GameDir = $gameDir
# A shared import keeps the build-hash.txt of the game it was imported from beside its unity folder.
$stock = Get-Item -LiteralPath (Join-Path $project 'Assets/Blueprinter/_donotship') -Force -ErrorAction SilentlyContinue
if (-not $stock) { Fail 'no game import in unity; run tools/Link-WorktreeAssets.ps1, or import the game as BUILD.md describes' }
$import = [IO.Path]::GetFullPath((Join-Path ($stock.ResolveLinkTarget($true) ?? $stock).FullName '../../../..'))
$importHash, $gameHash = foreach ($folder in $import, $gameDir) { "$(Get-Content -Raw -LiteralPath (Join-Path $folder 'build-hash.txt') -ErrorAction SilentlyContinue)".Trim() }
if (-not $importHash -or -not $gameHash) {
    Write-Output "import: game version not checked, no build-hash.txt in $($importHash ? $gameDir : $import)"
} elseif ($importHash -ne $gameHash) {
    Fail "the game import $import is from game build $importHash, but the game in $gameDir is build $gameHash; make a new import from this game version, or build against the game the import came from"
} else { Write-Output "import: $import matches the game, build $gameHash" }
$dotnetOut = Join-Path $repo '.cache/build-staging/dotnet'
# --no-incremental: an up-to-date skip would leave a DLL older than this run.
$devProperty = if ($Dev) { 'true' } else { 'false' }
& dotnet build $csproj -c Release "-p:IcarusDev=$devProperty" --no-incremental -o $dotnetOut --nologo |
    ForEach-Object { Write-Host "[$buildKind build] $_" }
if ($LASTEXITCODE -ne 0) { Fail "dotnet build exited $LASTEXITCODE" }
$dll = Join-Path $dotnetOut 'Icarus.dll'
if (-not (Test-Path -LiteralPath $dll) -or (Get-Item -LiteralPath $dll).LastWriteTimeUtc -lt $runStart) { Fail "dotnet build produced no fresh $dll" }
$plugins = Join-Path $project 'Assets/Plugins'
New-Item -ItemType Directory -Force $plugins | Out-Null
Copy-Item -LiteralPath $dll -Destination $plugins -Force
# The editor unloads Icarus.dll unless BepInEx and its own references resolve, and the project's imported game
# assemblies don't include them. Blueprinter never bundles a .dll.
$references = Join-Path $plugins 'BepInEx'
New-Item -ItemType Directory -Force $references | Out-Null
foreach ($name in 'BepInEx.dll', '0Harmony.dll', 'Mono.Cecil.dll', 'MonoMod.Utils.dll', 'MonoMod.RuntimeDetour.dll') {
    $source = Join-Path $gameDir "BepInEx/core/$name"
    $target = Join-Path $references $name
    if (-not (Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
        if ((Get-Item -LiteralPath $references).LinkType) { Fail "the linked import's BepInEx/$name is not the game's; update it in the import" }
        Copy-Item -LiteralPath $source -Destination $target -Force
    }
}
Write-Output "dotnet: built and copied Icarus.dll ($buildKind build) to unity/Assets/Plugins"

$versionLine = Select-String -LiteralPath (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -Pattern '^m_EditorVersion: (\S+)$'
$unityVersion = $versionLine.Matches[0].Groups[1].Value
if (-not $UnityPath) {
    $candidates = @(
        foreach ($root in 'HKLM:/SOFTWARE', 'HKLM:/SOFTWARE/WOW6432Node', 'HKCU:/SOFTWARE') {
            $icon = Get-ItemPropertyValue -LiteralPath "$root/Microsoft/Windows/CurrentVersion/Uninstall/Unity $unityVersion" -Name DisplayIcon -ErrorAction SilentlyContinue
            if ($icon) { ($icon -replace ',\s*-?\d+\s*$', '').Trim().Trim('"') }
        }
        Join-Path $env:ProgramFiles "Unity/Hub/Editor/$unityVersion/Editor/Unity.exe"
    )
    $UnityPath = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (-not $UnityPath -or ((Get-Item -LiteralPath $UnityPath).VersionInfo.ProductVersion -split '_')[0] -ne $unityVersion) {
    Fail "Unity $unityVersion not found; pass -UnityPath"
}

# A crashed batch run leaves the lockfile behind; only a held lock means an editor has the project open.
$lock = Join-Path $project 'Temp/UnityLockfile'
if (Test-Path -LiteralPath $lock) {
    try { [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None').Dispose() }
    catch [IO.IOException] { Fail 'an editor holds unity/Temp/UnityLockfile; close it first' }
}

# The game's components resolve only once its two script assemblies sit in Library/ScriptAssemblies. A fresh
# worktree's first import rebuilds that folder without them (tools/Link-WorktreeAssets.ps1 copies them in), so the
# build then finds every stock prefab with missing scripts; putting them back and running once more fixes it.
$scriptAssemblies = Join-Path $project 'Library/ScriptAssemblies'
function Get-MissingGameAssemblies {
    foreach ($name in 'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll') {
        $source = Join-Path $project "Packages/nuclearoption/$name"
        $target = Join-Path $scriptAssemblies $name
        if (-not (Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) { $name }
    }
}
$restoredAssemblies = $false

for ($attempt = 1; ; $attempt++) {
    $log = Join-Path $logs ('unity-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ') + "-try$attempt.log")
    $arguments = @('-batchmode', '-quit', '-projectPath', "`"$project`"", '-executeMethod', $ExecuteMethod, '-logFile', "`"$log`"")
    $unityClock = [Diagnostics.Stopwatch]::StartNew()
    $unity = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $null = $unity.Handle  # cache the handle, or ExitCode reads back empty after exit
    Write-Output "unity: attempt $attempt, pid $($unity.Id), log $log"
    if (-not $unity.WaitForExit([int]$deadline.TotalMilliseconds)) {
        $unity.Kill()
        $unity.WaitForExit()
        Fail "Unity passed the $($deadline.TotalMinutes) minute deadline and was killed; log $log"
    }
    $exitCode = $unity.ExitCode
    Write-Output "unity: exit $exitCode after $([int]$unityClock.Elapsed.TotalSeconds) s"
    $licensed = -not (Select-String -LiteralPath $log -SimpleMatch $licenseFailure -Quiet)
    $missingAssemblies = @(Get-MissingGameAssemblies)
    if ($exitCode -ne 0 -and $licensed -and $missingAssemblies -and -not $restoredAssemblies) {
        foreach ($name in $missingAssemblies) {
            $target = Join-Path $scriptAssemblies $name
            if (Test-Path -LiteralPath $target) { Set-ItemProperty -LiteralPath $target -Name IsReadOnly -Value $false }
            Copy-Item -LiteralPath (Join-Path $project "Packages/nuclearoption/$name") -Destination $target -Force
            Set-ItemProperty -LiteralPath $target -Name IsReadOnly -Value $true
        }
        $restoredAssemblies = $true
        Write-Output "unity: the import dropped $($missingAssemblies -join ', ') from Library/ScriptAssemblies; restored, retrying"
        continue
    }
    if ($exitCode -eq 0 -or $licensed -or $attempt -gt $maxLicenseRetries) { break }
    Write-Output "unity: license check failed, retrying in 30 s ($attempt of $maxLicenseRetries retries)"
    Start-Sleep -Seconds 30
}

$problems = @()
if ($exitCode -ne 0) { $problems += "Unity exited $exitCode" }
if (-not $licensed) { $problems += "license not found after $maxLicenseRetries retries" }
$markers = @(Select-String -LiteralPath $log -Pattern '^\[Icarus\] Build complete: (.+)$')
if ($markers.Count -ne 1) { $problems += "$($markers.Count) completion lines, expected 1" }
$captured = @(Select-String -LiteralPath $log -SimpleMatch '[Icarus] Captured build error')
if ($captured.Count -gt 0) { $problems += "$($captured.Count) captured build errors" }
$passed = @(Select-String -LiteralPath $log -Pattern '^\[Icarus\] check (A\d+) PASS' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)
$missing = @($checks | Where-Object { $_ -notin $passed })
if ($missing.Count -gt 0) { $problems += "authoring checks without a PASS: $($missing -join ', ')" }
# Logged at editor startup, before the build method's capture exists; a prefab bound to an unloaded assembly's scripts
# would ship with missing components.
$unloaded = @(Select-String -LiteralPath $log -Pattern "^Assembly '(.+)' will not be loaded due to errors", '^Unloading broken assembly (\S+)')
if ($unloaded.Count -gt 0) { $problems += 'Unity did not load ' + (($unloaded | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique) -join ', ') }
$nobp = if ($markers.Count -eq 1) { $markers[0].Matches[0].Groups[1].Value.Trim() }
if ($nobp -and -not (Test-Path -LiteralPath $nobp)) { $problems += "no .nobp at $nobp" }
elseif ($nobp -and (Get-Item -LiteralPath $nobp).LastWriteTimeUtc -lt $runStart) { $problems += "stale .nobp, last written $((Get-Item -LiteralPath $nobp).LastWriteTime) before this run" }
if ($problems) {
    Select-String -LiteralPath $log -Pattern 'error CS\d+|Captured build error|check A\d+ FAIL|executeMethod (class|method)|Exception:|will not be loaded|Unable to resolve reference|broken assembly' |
        Select-Object -First 8 | ForEach-Object { Write-Output "  log: $($_.Line.Trim())" }
    Fail (($problems -join '; ') + "; log $log")
}

$versionFile = Join-Path $dotnetOut 'game-version.txt'
[IO.File]::WriteAllText($versionFile, $gameVersion)
$outputs = @($nobp, $dll, $versionFile)
$sums = foreach ($file in $outputs) {
    Copy-Item -LiteralPath $file -Destination $build -Force
    $name = Split-Path -Leaf $file
    (Get-FileHash -LiteralPath (Join-Path $build $name) -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $name
}
[IO.File]::WriteAllLines((Join-Path $build 'SHA256SUMS.txt'), [string[]]$sums)
Write-Output "B0 PASS: build/$(Split-Path -Leaf $nobp) $($sums[0].Substring(0, 12)) with Icarus.dll $($sums[1].Substring(0, 12)) ($buildKind build), checks $($passed -join ' '), $attempt Unity attempt(s) ($([int]$clock.Elapsed.TotalSeconds) s)"
