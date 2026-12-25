# Builds and verifies a release without publishing. See docs/RELEASE.md.
param(
    [switch]$AllowDirty,
    [switch]$SkipBuild,
    [string]$NotesFile,
    [switch]$CheckOnly,
    [string]$GameDir
)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$modId = 'baanish.icarus'
$repository = 'baanish/F-204-Icarus-II'
function Fail([string]$why) { Write-Output "RELEASE FAIL: $why"; exit 1 }
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Invoke-Git {
    $result = & git -C $repo @args
    if ($LASTEXITCODE -ne 0) { Fail "git $($args -join ' ') exited $LASTEXITCODE" }
    $result
}
if ($SkipBuild -and -not $AllowDirty) { Fail '-SkipBuild requires -AllowDirty; releases must build from the release commit' }

$status = @(Invoke-Git status --porcelain)
if ($status.Count -and -not $AllowDirty) { Fail 'the tree is dirty; commit the release source first (-AllowDirty is for local checks)' }
$commit = Invoke-Git rev-parse HEAD
$commitTime = [DateTimeOffset]::FromUnixTimeSeconds([long](Invoke-Git log -1 --format=%ct $commit))
$version = [regex]::Match((Get-Content -LiteralPath (Join-Path $repo 'src/Icarus/IcarusPlugin.cs') -Raw), 'const string Version = "([^"]+)"').Groups[1].Value
$projectVersion = ([xml](Get-Content -LiteralPath (Join-Path $repo 'src/Icarus/Icarus.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$bundleVersion = (Get-Content -LiteralPath (Join-Path $repo 'unity/Assets/Blueprinter/Mods/icarus/modinfo.json') -Raw | ConvertFrom-Json).version
$changelogTop = [regex]::Match((Get-Content -LiteralPath (Join-Path $repo 'CHANGELOG.md') -Raw), '(?m)^## ([^\r\n]+)').Groups[1].Value
$changelogVersion = [regex]::Match($changelogTop, '^(\d+\.\d+\.\d+)(?:\s|$)').Groups[1].Value
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $version -ne $projectVersion -or $version -ne $bundleVersion -or $version -ne $changelogVersion) {
    Fail "versions disagree: plugin $version, project $projectVersion, modinfo $bundleVersion, changelog $changelogVersion"
}
$credits = @{
    'audio/CREDITS.md' = 'unity/Assets/Blueprinter/Mods/icarus/Audio/CREDITS.md'
    'fonts/OFL.txt' = 'art/textures/fonts/OFL.txt'
}
foreach ($path in @('README.md', 'LICENSE', 'tools/Verify-Release.ps1') + @($credits.Values)) {
    if (-not (Test-Path -LiteralPath (Join-Path $repo $path) -PathType Leaf)) { Fail "$path is missing" }
}
& python (Join-Path $repo 'tools/export_manifest.py')
if ($LASTEXITCODE -ne 0) { Fail 'exports do not match art/export-manifest.json' }
# The checkout that built the skin has the texture sources (docs/RELEASE.md).
& python (Join-Path $repo 'art/textures/texture_sources.py')
if ($LASTEXITCODE -ne 0) { Fail 'texture sources are missing; package from the checkout that built this skin, or fetch sources that match art/textures/texture-sources.json (docs/RELEASE.md)' }
# Only the release named here carries the texture-sources ZIP, so later releases must pin the same files.
$sourcesVersion = (Get-Content -LiteralPath (Join-Path $repo 'tools/texture-sources-release.txt') -Raw).Trim()
if ($sourcesVersion -cne $version) {
    & git -C $repo diff --quiet "v$sourcesVersion" -- art/textures/texture-sources.json
    if ($LASTEXITCODE -eq 1) { Fail "the texture sources changed since v$sourcesVersion; set tools/texture-sources-release.txt to $version so this release attaches them (docs/RELEASE.md)" }
    if ($LASTEXITCODE -ne 0) { Fail "could not compare the texture sources with v$sourcesVersion; fetch that tag" }
}
if ($CheckOnly) { Write-Output "RELEASE CHECK PASS: $version at $commit; no build performed"; exit 0 }
& python -m unittest discover -s (Join-Path $repo 'tests') -p test_release_tools.py
if ($LASTEXITCODE -ne 0) { Fail 'release tool tests failed' }
$changes = if ($NotesFile) { Get-Content -LiteralPath $NotesFile -Raw } else { '' }

# Unity regenerates prefab fileIDs. Every other tracked source must survive the build.
# Hash text with normalized line endings so checkout CRLF conversion is not an asset change.
function Get-InputState {
    foreach ($path in @(Invoke-Git ls-files -- . ':(exclude,glob)unity/Assets/Blueprinter/Mods/icarus/**/*.prefab')) {
        $full = Join-Path $repo $path
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { "$path missing"; continue }
        $bytes = [IO.File]::ReadAllBytes($full)
        if ([Array]::IndexOf($bytes, [byte]0) -lt 0) {
            $bytes = [Text.Encoding]::UTF8.GetBytes([Text.Encoding]::UTF8.GetString($bytes).Replace("`r`n", "`n"))
        }
        "$path $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))"
    }
}
$nobpName = "icarus_$version.nobp"
$nobpPrefix = $null
if (-not $SkipBuild) {
    $before = @(Get-InputState) -join "`n"
    Write-Output "release: $modId $version from $commit; building"
    $buildLast = $null
    & pwsh -NoProfile -File (Join-Path $repo 'tools/Build-Icarus.ps1') @($GameDir ? @('-GameDir', $GameDir) : @()) | ForEach-Object { Write-Output "  $_"; $buildLast = $_ }
    if ($LASTEXITCODE -ne 0 -or $buildLast -notmatch '^B0 PASS: build/(\S+) ([0-9a-f]{12}) with Icarus\.dll') { Fail "the build did not pass: $buildLast" }
    $builtName = $Matches[1]
    $nobpPrefix = $Matches[2]
    if ($builtName -cne $nobpName) { Fail "the build wrote $builtName, expected $nobpName" }
    if ((@(Get-InputState) -join "`n") -cne $before) { Fail 'the build changed tracked inputs other than generated prefabs' }
    if (-not $AllowDirty -and @(Invoke-Git ls-files --others --exclude-standard).Count) { Fail 'the build created untracked inputs; review and commit them first' }
} else {
    Write-Output "release: reusing build/$nobpName and build/Icarus.dll for a local packaging check"
    # The verifier refuses a dev build's plugin at the end; say so before the archives and kit are built.
    $marker = [Text.Encoding]::Latin1.GetString([Text.Encoding]::Unicode.GetBytes('StageLogging'))
    if ([Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes((Join-Path $repo 'build/Icarus.dll'))).Contains($marker, [StringComparison]::Ordinal)) {
        Fail 'build/Icarus.dll is a dev build; run tools/Build-Icarus.ps1 without -Dev first'
    }
}
# The bundle's liveries are the textures faction_marks.py painted: each must carry its roundels, never a logo-free map.
$marks = @(& python (Join-Path $repo 'art/textures/faction_marks.py') verify-marked 2>&1)
if ($LASTEXITCODE -ne 0) { Fail "the liveries lack their faction roundels: $(@($marks | Where-Object { "$_" -match '^FACTION MARKS FAIL' })[0])" }

# Match the build's machine-wide mutex while checking and copying its paired outputs.
$buildLock = [Threading.Mutex]::new($false, 'Global\IcarusBuild')
try { [void]$buildLock.WaitOne() }
catch {
    $e = $_.Exception
    while ($e -and $e -isnot [Threading.AbandonedMutexException]) { $e = $e.InnerException }
    if (-not $e) { throw }
}
try {
    $build = Join-Path $repo 'build'
    $sums = @{}
    foreach ($line in Get-Content -LiteralPath (Join-Path $build 'SHA256SUMS.txt')) {
        if ($line -match '^([0-9a-f]{64})  (\S+)$') { $sums[$Matches[2]] = $Matches[1] }
    }
    if (-not $sums.ContainsKey($nobpName) -or ($nobpPrefix -and -not $sums[$nobpName].StartsWith($nobpPrefix))) { Fail 'another build replaced build/ after this one passed' }
    foreach ($name in $nobpName, 'Icarus.dll', 'game-version.txt') {
        if (-not $sums.ContainsKey($name) -or (Get-Sha256 (Join-Path $build $name)) -cne $sums[$name]) { Fail "build/$name differs from build/SHA256SUMS.txt" }
    }
    $assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $build 'Icarus.dll'))
    if ($assembly.Name -cne 'Icarus' -or $assembly.Version.ToString(3) -ne $version) { Fail "build/Icarus.dll is $($assembly.FullName)" }
    $local = if ($AllowDirty) { '-LOCAL' } else { '' }
    $tag = "v$version$local"
    $out = Join-Path $repo ('.cache/release/' + $tag + '-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
    New-Item -ItemType Directory -Path $out | Out-Null
    Copy-Item -LiteralPath (Join-Path $build 'game-version.txt') -Destination $out
    $gameVersion = [IO.File]::ReadAllText((Join-Path $out 'game-version.txt'))
    $metaPath = Join-Path $out 'meta.json'
    [ordered]@{
        id = $modId; sourceCommit = $commit; local = [bool]$AllowDirty
        bundle = [ordered]@{ fileName = $nobpName; hash = "sha256:$($sums[$nobpName])" }
        artifact = [ordered]@{
            fileName = 'Icarus.dll'; version = $version; category = 'preRelease'; type = 'plugin'
            gameVersion = $gameVersion; downloadUrl = ''; hash = "sha256:$(Get-Sha256 (Join-Path $build 'Icarus.dll'))"
            dependencies = @([ordered]@{ id = 'com.nikkorap.blueprinter'; version = '2.2.0' })
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $metaPath -Encoding utf8NoBOM
    $sourceUrl = "https://github.com/$repository/blob/v$version"
    $readme = Get-Content -LiteralPath (Join-Path $repo 'README.md') -Raw
    $readme = [regex]::Replace($readme, '(?<lead>!?\[[^\]]*\]\()(?<path>[^)\s]+)(?<tail>\))', {
        param($match)
        $path = $match.Groups['path'].Value
        if ($path -match '^(?:[a-z][a-z0-9+.-]*:|/|#)') { return $match.Value }
        $match.Groups['lead'].Value + "$sourceUrl/" + ($path -replace '^\./', '') + $match.Groups['tail'].Value
    })
    $readmePath = Join-Path $out 'README.md'
    [IO.File]::WriteAllText($readmePath, $readme, [Text.UTF8Encoding]::new($false))
    $files = @{
        'Icarus.dll' = Join-Path $build 'Icarus.dll'
        $nobpName = Join-Path $build $nobpName
        'meta.json' = $metaPath
        'README.md' = $readmePath
        'LICENSE' = Join-Path $repo 'LICENSE'
    }
    foreach ($name in $credits.Keys) { $files[$name] = Join-Path $repo $credits[$name] }

    # Sorted entries and the commit's UTC time make identical inputs byte-identical. BepInEx keeps its saved version for a
    # DLL whose date hasn't changed, so a date shared by every release would hide an update unzipped by hand.
    function Write-ReleaseArchive([string]$name, [string]$prefix) {
        $path = Join-Path $out $name
        $archive = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $names = [string[]]@($files.Keys)
            [Array]::Sort($names, [StringComparer]::Ordinal)
            foreach ($file in $names) {
                $entry = $archive.CreateEntry($prefix + $file, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $commitTime
                $source = [IO.File]::OpenRead($files[$file])
                try {
                    $target = $entry.Open()
                    try { $source.CopyTo($target) } finally { $target.Dispose() }
                } finally { $source.Dispose() }
            }
        } finally { $archive.Dispose() }
        $path
    }
    $zips = @(
        Write-ReleaseArchive "Icarus-$tag-nomm.zip" ''
        Write-ReleaseArchive "Icarus-$tag-plugin-only.zip" "BepInEx/plugins/$modId/"
    )
} finally { $buildLock.ReleaseMutex(); $buildLock.Dispose() }
# Build the ZIP even when it is not attached: that checks the sources on disk against their pins.
$sourcesLast = $null
& pwsh -NoProfile -File (Join-Path $repo 'tools/Build-TextureSources.ps1') | ForEach-Object { Write-Output "  $_"; $sourcesLast = $_ }
if ($LASTEXITCODE -ne 0) { Fail "the texture-sources ZIP did not build: $sourcesLast" }
if ($sourcesVersion -ceq $version) {
    $sourcesZip = Join-Path $out "Icarus-$tag-texture-sources.zip"
    Copy-Item -LiteralPath (Join-Path $repo ".cache/texture-sources/Icarus-v$version-texture-sources.zip") -Destination $sourcesZip
    $zips += $sourcesZip
}

$kitLast = $null
& pwsh -NoProfile -File (Join-Path $repo 'tools/Build-LiveryKit.ps1') | ForEach-Object { Write-Output "  $_"; $kitLast = $_ }
if ($LASTEXITCODE -ne 0) { Fail "the livery kit ZIP did not build: $kitLast" }
$kitName = "icarus_livery_kit_$version$local.zip"
$kitZip = Join-Path $out $kitName
Copy-Item -LiteralPath (Join-Path $build "icarus_livery_kit_$version.zip") -Destination $kitZip
$zips += $kitZip

$releaseUrl = "https://github.com/$repository/releases/download/$tag"
$notes = @(
    "# F-204 Icarus II $tag", '',
    "Built against Nuclear Option $gameVersion. Requires BepInEx 5 and Blueprinter 2.2.0 or later. Blueprinter is a separate dependency and is not bundled.", '',
    'Two-PC multiplayer validation is pending. This is a prerelease.', ''
)
if ($changes) { $notes += @('## Changes', '', $changes.Trim(), '') }
else { $notes += @('## Changes', '', "See the [changelog]($sourceUrl/CHANGELOG.md).", '') }
$notes += @(
    '## Install', '',
    'NOMM supplies the install folder for the flat NOMM archive. Confirm BepInEx 5 and Blueprinter 2.2.0+ are installed and Blueprinter is enabled.', '',
    'For manual installation, close the game. If you''re upgrading, remove the old `icarus_<version>.nobp` from anywhere under `BepInEx/plugins`. Keep `BepInEx/config/baanish.icarus.cfg`.', '',
    "Extract [Icarus-$tag-plugin-only.zip]($releaseUrl/Icarus-$tag-plugin-only.zip) beside NuclearOption.exe to install ``Icarus.dll`` and ``$nobpName`` in ``BepInEx/plugins/baanish.icarus/``. Replace ``Icarus.dll`` if prompted.", '',
    "[Install instructions]($sourceUrl/README.md#install) | [Known issues]($sourceUrl/README.md#known-issues)", '',
    "[Icarus-v$sourcesVersion-texture-sources.zip](https://github.com/$repository/releases/download/v$sourcesVersion/Icarus-v$sourcesVersion-texture-sources.zip) holds the generated texture source images for rebuilding the skin; installing and playing do not need it.", '',
    "[$kitName]($releaseUrl/$kitName) holds the paint model, templates and builder for custom liveries. See the [livery kit guide]($sourceUrl/docs/livery-kit/README.md).", '',
    "Source commit: [$commit](https://github.com/$repository/commit/$commit).", '',
    "[SHA256SUMS.txt]($releaseUrl/SHA256SUMS.txt) covers every ZIP attached to this release."
)
if ($AllowDirty) { $notes = @('LOCAL REHEARSAL. NEVER PUBLISH. sourceCommit names the base commit; the payload includes uncommitted changes.', '') + $notes }
$notes | Set-Content -LiteralPath (Join-Path $out 'RELEASE-NOTES.md') -Encoding utf8NoBOM
[IO.File]::WriteAllLines((Join-Path $out 'SHA256SUMS.txt'), [string[]]@($zips | ForEach-Object { (Get-Sha256 $_) + '  ' + (Split-Path -Leaf $_) }))
$verifyArgs = @('-Directory', $out, '-Tag', "v$version")
if ($AllowDirty) { $verifyArgs += '-AllowLocal' }
& pwsh -NoProfile -File (Join-Path $repo 'tools/Verify-Release.ps1') @verifyArgs
if ($LASTEXITCODE -ne 0) { Fail 'the packaged release failed verification' }
Write-Output "package: $out"
foreach ($zip in $zips) { Write-Output "  $(Split-Path -Leaf $zip) $((Get-Item -LiteralPath $zip).Length) bytes sha256 $(Get-Sha256 $zip)" }
Write-Output "RELEASE $(if ($AllowDirty) { 'LOCAL (never publish)' } else { 'PASS' }): $out (HEAD $commit)"
