<#
Builds one Myria World (Mono) alpha release end-to-end (FG7), modelled on Myria.Wpf/Setup/release.ps1:
  publish the Mono client (self-contained win-x64 folder) -> sign the exe -> build the installer -> sign it
  publish the Mono realm (MyriaMonoRealm) for win-x64 + linux-x64 (self-contained) -> zip each
  -> (optionally, -Publish) upload to the game's own server over SSH, next to the WPF releases:
     ~/myria-web/downloads/mono (served at /downloads/mono/; the client's UpdateService reads
     latest.json there), made live by ~/myria-ops/publish-mono-release.sh on that server.

Run it from a release checkout (like D:\Myria Games\Myria.Release), with the repos side by side:
  Myria.Lib (branch v0.3 until v0.3 is merged into main), Myria.World (Myria.Mono.Lib),
  Myria.Mono, Myria.Server.MonoRealm, each committed and on origin/<its branch>.
Mono isn't released until v0.3 is on main; until then this is for test builds
(e.g. D:\Myria Games\Myria.Release\v0.3).

Requires: the "CN=MyriaRPG Alpha, O=Rhyen" code-signing certificate in Cert:\CurrentUser\My
(Myria.Wpf/Setup/New-SigningCert.ps1; the client pins its thumbprint), Inno Setup 6 or 7, the
Windows SDK's signtool, and for -Publish SSH key login to the release server and the server-side
publish script (it does NOT reuse WPF's publish-release.sh: that one also updates the classic realm).

Usage:
  .\release.ps1                                   # build + sign everything, don't publish
  .\release.ps1 -AllowUnreleasedCode              # local test build of uncommitted code (never with -Publish)
  .\release.ps1 -Publish -NotesEn "- Fixed X" -NotesDe "- X behoben"
#>

param(
    [string]$LibPath = "$PSScriptRoot\..\..\Myria.Lib",
    [string]$LibBranch = "v0.3",                                   # main once v0.3 is merged
    [string]$MonoLibPath = "$PSScriptRoot\..\..\Myria.World",
    [string]$RealmPath = "$PSScriptRoot\..\..\Myria.Server.MonoRealm",
    [string]$CertSubject = "CN=MyriaRPG Alpha, O=Rhyen",
    [string]$ReleaseHost = "admin@192.168.1.1",
    [string]$ReleaseDownloadsDir = "myria-web/downloads/mono",
    [string]$ReleasePublishScript = "myria-ops/publish-mono-release.sh",
    [string]$NotesEn = "",
    [string]$NotesDe = "",
    [switch]$Publish,
    [switch]$Force,
    [switch]$SkipRealm,
    [switch]$AllowVulnerable,
    [switch]$AllowOutdatedRuntime,
    [switch]$AllowUnreleasedCode,
    [string]$ReleaseSigningKey = "$HOME\.ssh\myria_release_signing"
)

$ErrorActionPreference = "Stop"

$RepoRoot     = Resolve-Path "$PSScriptRoot\.."
$CsprojPath   = Join-Path $RepoRoot "Myria.Mono.csproj"
$RealmCsproj  = Join-Path $RealmPath "Myria.Server.MonoRealm\Myria.Server.MonoRealm.csproj"
$TimestampUrl = "http://timestamp.digicert.com"

# ── 0. Preconditions ─────────────────────────────────────────────────────────
$SigningCert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
               Where-Object { $_.Subject -eq $CertSubject } |
               Sort-Object NotBefore -Descending | Select-Object -First 1
if (-not $SigningCert) {
    Write-Host "No code-signing cert with subject '$CertSubject' in Cert:\CurrentUser\My (Myria.Wpf/Setup/New-SigningCert.ps1)." -ForegroundColor Red
    exit 1
}
$Thumbprint = $SigningCert.Thumbprint
Write-Host "Signing with cert thumbprint: $Thumbprint"

function Find-Iscc {
    foreach ($path in "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
                      "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") {
        if (Test-Path $path) { return $path }
    }
    return $null
}
function Find-SignTool {
    foreach ($pattern in "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe",
                         "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Shared\NuGetPackages\microsoft.windows.sdk.buildtools\*\bin\*\x64\signtool.exe") {
        $found = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}
$IsccPath = Find-Iscc
if (-not $IsccPath) { Write-Host "Inno Setup compiler (ISCC.exe) not found - install Inno Setup 6 or 7." -ForegroundColor Red; exit 1 }
$SignTool = Find-SignTool
if (-not $SignTool) { Write-Host "signtool.exe not found - install the Windows SDK." -ForegroundColor Red; exit 1 }
foreach ($p in $LibPath, $MonoLibPath) {
    if (-not (Test-Path $p)) { Write-Host "Missing $p - the repos must sit side by side (see the header)." -ForegroundColor Red; exit 1 }
}
if (-not $SkipRealm -and -not (Test-Path $RealmCsproj)) { Write-Host "Mono realm not found at $RealmCsproj (or pass -SkipRealm)." -ForegroundColor Red; exit 1 }

if ($Publish) {
    foreach ($tool in "ssh", "scp") {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { Write-Host "-Publish needs '$tool' on PATH." -ForegroundColor Red; exit 1 }
    }
    & ssh -o BatchMode=yes -o ConnectTimeout=10 $ReleaseHost "test -f ~/$ReleasePublishScript"
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Cannot reach '$ReleaseHost' with key login, or ~/$ReleasePublishScript doesn't exist there yet." -ForegroundColor Red
        Write-Host "The Mono releases need their own publish script on the server (see Myria.Mono/Setup/README.md)." -ForegroundColor Red
        exit 1
    }
    if (-not (Test-Path $ReleaseSigningKey)) { Write-Host "Release signing key $ReleaseSigningKey missing (created by Myria.Wpf's release.ps1)." -ForegroundColor Red; exit 1 }
}

# ── 1. Version ───────────────────────────────────────────────────────────────
if ((Get-Content $CsprojPath -Raw) -notmatch "<Version>([\d\.]+)</Version>") { Write-Host "No <Version> in $CsprojPath" -ForegroundColor Red; exit 1 }
$Version = $Matches[1]
Write-Host "Building Myria World alpha $Version" -ForegroundColor Cyan

# ── 1b. Supply chain (as Myria.Wpf: no known-vulnerable packages, newest runtime patch) ──
$ShippedProjects = @($CsprojPath)
if (-not $SkipRealm) { $ShippedProjects += $RealmCsproj }

function Test-NoVulnerablePackages {
    $problems = @()
    foreach ($proj in $ShippedProjects) {
        $json = & dotnet list $proj package --vulnerable --include-transitive --format json 2>$null
        if ($LASTEXITCODE -ne 0) { $problems += "$proj : 'dotnet list package --vulnerable' failed"; continue }
        $report = ($json -join "`n") | ConvertFrom-Json
        foreach ($p in $report.projects) { foreach ($fw in @($p.frameworks)) {
            foreach ($pkg in @($fw.topLevelPackages) + @($fw.transitivePackages)) {
                if ($pkg -and $pkg.vulnerabilities) {
                    $ids = ($pkg.vulnerabilities | ForEach-Object { "$($_.severity) $($_.advisoryurl)" }) -join ", "
                    $problems += "$(Split-Path $p.path -Leaf): $($pkg.id) $($pkg.resolvedVersion) - $ids"
                }
            }
        } }
    }
    return $problems
}

function Test-RuntimeIsCurrent {
    $problems = @()
    $channels = $ShippedProjects | ForEach-Object { if ((Get-Content $_ -Raw) -match "<TargetFramework>net(\d+\.\d+)") { $Matches[1] } } | Sort-Object -Unique
    try { $index = Invoke-RestMethod "https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json" -TimeoutSec 30 }
    catch { return @("could not read the official .NET release index ($($_.Exception.Message))") }
    Push-Location $RepoRoot
    try { $sdkVersion = (& dotnet --version).Trim() } finally { Pop-Location }
    $script:BuildSdk = $sdkVersion
    $sdkLine = & dotnet --list-sdks | Where-Object { $_ -like "$sdkVersion *" } | Select-Object -First 1
    $sdkDir = Join-Path ($sdkLine -replace '^.*\[(.*)\]$', '$1') $sdkVersion
    $bundled = Get-Content (Join-Path $sdkDir "Microsoft.NETCoreSdk.BundledVersions.props") -Raw
    foreach ($ch in $channels) {
        $entry = $index.'releases-index' | Where-Object { $_.'channel-version' -eq $ch }
        if (-not $entry) { $problems += ".NET $ch is not in the official release index"; continue }
        if ($entry.'support-phase' -eq 'eol') { $problems += ".NET $ch is out of support since $($entry.'eol-date')" }
        $pattern = 'KnownFrameworkReference Include="Microsoft.NETCore.App"\s+TargetFramework="net' + [regex]::Escape($ch) + '"[^>]*?LatestRuntimeFrameworkVersion="([^"]+)"'
        if ($bundled -notmatch $pattern) { $problems += "SDK $sdkVersion has no runtime pack for net$ch"; continue }
        $have = $Matches[1]; $latest = $entry.'latest-runtime'
        $script:BuildRuntime = (@($script:BuildRuntime, "net$ch $have") | Where-Object { $_ }) -join ", "
        if ([version]$have -lt [version]$latest) { $problems += "SDK $sdkVersion bundles .NET runtime $have, but $latest is out - update the .NET SDK first" }
        else { Write-Host "  .NET $ch runtime $have = newest patch" -ForegroundColor Green }
    }
    return $problems
}

Write-Host "`nChecking packages for known vulnerabilities..." -ForegroundColor Cyan
$vulnerable = @(Test-NoVulnerablePackages)
if ($vulnerable.Count -gt 0) {
    $vulnerable | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    if (-not $AllowVulnerable) { Write-Host "Stopping (re-run with -AllowVulnerable only if assessed)." -ForegroundColor Red; exit 1 }
} else { Write-Host "  none found" -ForegroundColor Green }
Write-Host "Checking the bundled .NET runtime is current..." -ForegroundColor Cyan
$outdated = @(Test-RuntimeIsCurrent)
if ($outdated.Count -gt 0) {
    $outdated | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    if (-not $AllowOutdatedRuntime) { Write-Host "Stopping (re-run with -AllowOutdatedRuntime only if you know why)." -ForegroundColor Red; exit 1 }
}

# ── 1c. Provenance: committed, pushed code only; BUILDINFO records it ─────────
. (Join-Path $PSScriptRoot "ReleaseChecks.ps1")
$ReleaseRepos = @(@{ Path = $RepoRoot; Branch = "main" }, @{ Path = $MonoLibPath; Branch = "main" }, @{ Path = $LibPath; Branch = $LibBranch })
if (-not $SkipRealm) { $ReleaseRepos += @{ Path = $RealmPath; Branch = "main" } }
Write-Host "Checking that every repo is committed and on its origin branch..." -ForegroundColor Cyan
$RepoStates = @($ReleaseRepos | ForEach-Object { Get-RepoReleaseState -Path $_.Path -Branch $_.Branch })
$unreleased = @($RepoStates | Where-Object { $_.Problems.Count -gt 0 })
foreach ($s in $RepoStates) {
    if ($s.Problems.Count -eq 0) { Write-Host ("  {0,-24} {1}" -f $s.Name, $s.Commit.Substring(0, 7)) -ForegroundColor Green }
    else { $s.Problems | ForEach-Object { Write-Host ("  {0,-24} {1}" -f $s.Name, $_) -ForegroundColor Red } }
}
if ($unreleased.Count -gt 0) {
    if (-not $AllowUnreleasedCode) { Write-Host "Stopping: commit and push first (-AllowUnreleasedCode for test builds only)." -ForegroundColor Red; exit 1 }
    if ($Publish) { Write-Host "Stopping: -AllowUnreleasedCode can't be combined with -Publish." -ForegroundColor Red; exit 1 }
    Write-Host "  -AllowUnreleasedCode: test build, marked as such in BUILDINFO." -ForegroundColor Yellow
}
$BuildInfoPath = Join-Path $PSScriptRoot "BUILDINFO_$Version.txt"
[System.IO.File]::WriteAllText($BuildInfoPath,
    (New-BuildInfo -Version $Version -States $RepoStates -Sdk $script:BuildSdk -Runtime $script:BuildRuntime -UnreleasedCode:($unreleased.Count -gt 0)),
    (New-Object System.Text.UTF8Encoding $false))

function Invoke-Sign {
    param([string]$FilePath)
    & $SignTool sign /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 "$FilePath"
    if ($LASTEXITCODE -ne 0) { throw "signtool failed on $FilePath" }
}

# ── 2. Publish the client (self-contained win-x64 folder: MonoGame reads Content\ from disk) ──
Write-Host "`nPublishing the Mono client..." -ForegroundColor Cyan
$PublishDir = Join-Path $RepoRoot "bin\publish-win-x64"
Remove-Item $PublishDir -Recurse -Force -ErrorAction SilentlyContinue
Push-Location $RepoRoot
try {
    dotnet publish Myria.Mono.csproj -c Release -r win-x64 --self-contained true -o $PublishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
} finally { Pop-Location }
$PublishedExe = Join-Path $PublishDir "Myria.Mono.exe"
if (-not (Test-Path $PublishedExe)) { Write-Host "Published exe not found at $PublishedExe" -ForegroundColor Red; exit 1 }
# Local state must never ship (settings, saves, logs from a dev run in the project folder).
Remove-Item (Join-Path $PublishDir "Data\settings.json"), (Join-Path $PublishDir "Data\saves"), (Join-Path $PublishDir "Data\Misc") -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "`nSigning Myria.Mono.exe..." -ForegroundColor Cyan
Invoke-Sign -FilePath $PublishedExe

# ── 3. Installer ─────────────────────────────────────────────────────────────
Write-Host "`nBuilding the installer..." -ForegroundColor Cyan
& $IsccPath "/DMyAppVersion=$Version" "/DPublishDir=$PublishDir" (Join-Path $PSScriptRoot "MyriaWorld_Setupscript.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed" }
$InstallerExe = Join-Path $PSScriptRoot "MyriaWorld_Setup.exe"
if (-not (Test-Path $InstallerExe)) { Write-Host "Installer not found at $InstallerExe" -ForegroundColor Red; exit 1 }
Write-Host "`nSigning the installer..." -ForegroundColor Cyan
Invoke-Sign -FilePath $InstallerExe
$VersionedInstallerName = "MyriaWorld_Setup_$Version.exe"
$VersionedInstallerPath = Join-Path $PSScriptRoot $VersionedInstallerName
Copy-Item $InstallerExe $VersionedInstallerPath -Force

# ── 4. The Mono realm, win-x64 + linux-x64, zipped ───────────────────────────
function New-ZipWithForwardSlashes {
    param([string]$SourceDir, [string]$DestZip)
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($DestZip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $root = (Resolve-Path -LiteralPath $SourceDir).Path.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
        Get-ChildItem -Path $root -Recurse -File | ForEach-Object {
            $relative = $_.FullName.Substring($root.Length + 1).Replace([IO.Path]::DirectorySeparatorChar, [char]47)
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $relative, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose() }
}
$RealmZips = @()
if (-not $SkipRealm) {
    $signersLine = if (Test-Path "$ReleaseSigningKey.pub") { 'myria-release namespaces="myria-release" ' + (Get-Content "$ReleaseSigningKey.pub" -Raw).Trim() } else { $null }
    foreach ($rid in "win-x64", "linux-x64") {
        Write-Host "`nPublishing MyriaMonoRealm ($rid)..." -ForegroundColor Cyan
        $out = Join-Path $RealmPath "bin\publish-$rid"
        Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
        dotnet publish $RealmCsproj -c Release -r $rid --self-contained true -o $out
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish ($rid realm) failed" }
        if ($signersLine) { [System.IO.File]::WriteAllText((Join-Path $out "release-signers"), $signersLine + "`n", (New-Object System.Text.UTF8Encoding $false)) }
        $zipPath = Join-Path $PSScriptRoot "MyriaMonoRealm_${rid}_$Version.zip"
        Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
        New-ZipWithForwardSlashes -SourceDir $out -DestZip $zipPath
        $RealmZips += @{ Kind = $(if ($rid -eq "win-x64") { "server-windows" } else { "server-linux" }); Path = $zipPath }
    }
}

Write-Host "`nBuild complete." -ForegroundColor Green
Write-Host "  Signed installer: $VersionedInstallerPath"
$RealmZips | ForEach-Object { Write-Host "  Realm: $($_.Path)" }
if (-not $Publish) { Write-Host "`nNot publishing (pass -Publish)." -ForegroundColor Yellow; exit 0 }

# ── 5. Publish on the game server, in the Mono folder ────────────────────────
# Same layout and signing as Myria.Wpf's releases: .incoming/<version>/ with SHA256SUMS (+ .sig),
# entry.json and BUILDINFO.txt; the server script verifies them and rewrites latest.json.
$Stage = Join-Path $PSScriptRoot "release-$Version"
Remove-Item $Stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $Stage | Out-Null
$fileEntries = @(); $sumLines = @()
foreach ($f in @(@{ Kind = "client-installer"; Path = $VersionedInstallerPath }) + $RealmZips) {
    $name = Split-Path $f.Path -Leaf
    Copy-Item $f.Path (Join-Path $Stage $name)
    $hash = (Get-FileHash -Algorithm SHA256 -Path $f.Path).Hash.ToLowerInvariant()
    $fileEntries += [ordered]@{ kind = $f.Kind; name = $name; sha256 = $hash; size = (Get-Item $f.Path).Length }
    $sumLines += "$hash  $name"
}
Copy-Item $BuildInfoPath (Join-Path $Stage "BUILDINFO.txt")
$sumLines += "$((Get-FileHash -Algorithm SHA256 -Path $BuildInfoPath).Hash.ToLowerInvariant())  BUILDINFO.txt"
$notes = [ordered]@{}
if ($NotesEn) { $notes.en = $NotesEn }
if ($NotesDe) { $notes.de = $NotesDe }
$entry = [ordered]@{ version = $Version; date = (Get-Date).ToString("yyyy-MM-dd"); notes = $notes; files = $fileEntries }
$utf8 = New-Object System.Text.UTF8Encoding $false
$sumsPath = Join-Path $Stage "SHA256SUMS"
[System.IO.File]::WriteAllText($sumsPath, (($sumLines -join "`n") + "`n"), $utf8)
[System.IO.File]::WriteAllText((Join-Path $Stage "entry.json"), ($entry | ConvertTo-Json -Depth 5), $utf8)
& ssh-keygen -Y sign -f $ReleaseSigningKey -n myria-release $sumsPath
if ($LASTEXITCODE -ne 0 -or -not (Test-Path "$sumsPath.sig")) { throw "signing SHA256SUMS failed - the build is kept, re-run to publish" }

$remoteIn = "$ReleaseDownloadsDir/.incoming/$Version"
Write-Host "`nUploading release $Version to ${ReleaseHost}:$ReleaseDownloadsDir ..." -ForegroundColor Cyan
& ssh -o BatchMode=yes $ReleaseHost "rm -rf ~/$remoteIn && mkdir -p ~/$remoteIn"
if ($LASTEXITCODE -ne 0) { throw "could not prepare the upload folder" }
Push-Location $Stage
try {
    $uploads = @(Get-ChildItem -File | ForEach-Object { $_.Name })
    & scp -o BatchMode=yes @uploads "${ReleaseHost}:$remoteIn/"
    if ($LASTEXITCODE -ne 0) { throw "upload failed" }
} finally { Pop-Location }
$publishArgs = if ($Force) { "$Version --force" } else { "$Version" }
& ssh -o BatchMode=yes $ReleaseHost "bash ~/$ReleasePublishScript $publishArgs"
if ($LASTEXITCODE -ne 0) { throw "publishing on $ReleaseHost failed (see output above)" }
Remove-Item $Stage -Recurse -Force
Write-Host "Myria World $Version is live." -ForegroundColor Green
