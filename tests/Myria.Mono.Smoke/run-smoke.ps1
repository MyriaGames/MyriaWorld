<#
End-to-end smoke run before a play-test: builds the Auth server (Myria.Server.Auth, v0.3) and the
Mono realm into a temporary folder, starts both on their own ports with throwaway databases (the dev
Auth on 5050 and the dev realm databases are untouched), runs two scripted players through the Mono
client's real login / realm list / join / create / enter code and then chat, parties, trading,
friends, guilds and shops, and stops the servers again.

Usage (from anywhere):
  .\run-smoke.ps1                        # ports 5150 (Auth) and 5151 (realm)
  .\run-smoke.ps1 -AuthPort 5250 -RealmPort 5251
  .\run-smoke.ps1 -Keep                  # leave the temp folder (logs, databases) for a look
Exit code 0 = everything passed.
#>
param(
    [int]$AuthPort = 5150,
    [int]$RealmPort = 5151,
    [string]$AuthPath  = "$PSScriptRoot\..\..\..\Myria.Server.Auth",
    [string]$RealmPath = "$PSScriptRoot\..\..\..\Myria.Server.MonoRealm\Myria.Server.MonoRealm",
    [switch]$Keep
)
$ErrorActionPreference = "Stop"

$work = Join-Path ([IO.Path]::GetTempPath()) "myria-mono-smoke-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory -Path $work | Out-Null
$procs = @()

function Wait-Url([string]$url, [int]$seconds = 60) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        try { Invoke-RestMethod $url -TimeoutSec 3 | Out-Null; return $true } catch { Start-Sleep -Milliseconds 500 }
    }
    return $false
}

function Start-Server([string]$exe, [string]$dir, [string]$name, [hashtable]$vars) {
    foreach ($k in $vars.Keys) { Set-Item "Env:$k" $vars[$k] }
    try {
        return Start-Process -FilePath $exe -WorkingDirectory $dir -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $work "$name.log") -RedirectStandardError (Join-Path $work "$name.err")
    } finally {
        foreach ($k in $vars.Keys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
    }
}

$exitCode = 1
try {
    Write-Host "Building Auth and the Mono realm into $work ..." -ForegroundColor Cyan
    dotnet build (Join-Path $AuthPath "Myria.Server.Auth.csproj") -c Debug -o (Join-Path $work "auth") -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "Auth build failed" }
    dotnet build (Join-Path $RealmPath "Myria.Server.MonoRealm.csproj") -c Debug -o (Join-Path $work "realm") -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "Mono realm build failed" }

    $authUrl = "http://localhost:$AuthPort"; $realmUrl = "http://localhost:$RealmPort"
    # Development settings, but own ports and databases; the Mono realm listed after the dev realms.
    $procs += Start-Server (Join-Path $work "auth\MyriaAuthServer.exe") (Join-Path $work "auth") "auth" @{
        ASPNETCORE_ENVIRONMENT = "Development"; Kestrel__Endpoints__Http__Url = $authUrl
        ConnectionStrings__DefaultConnection = "Data Source=$work\auth.db"
        Realms__3__Id = "mono-smoke"; Realms__3__Name = "Mono Smoke"; Realms__3__Url = $realmUrl; Realms__3__Client = "mono"
    }
    $procs += Start-Server (Join-Path $work "realm\MyriaMonoRealm.exe") (Join-Path $work "realm") "realm" @{
        ASPNETCORE_ENVIRONMENT = "Development"; Kestrel__Endpoints__Http__Url = $realmUrl
        ConnectionStrings__DefaultConnection = "Data Source=$work\monorealm.db"
    }
    if (-not (Wait-Url "$authUrl/api/realms?client=mono")) { throw "Auth didn't start on $authUrl (see $work\auth.log)" }
    if (-not (Wait-Url "$realmUrl/api/status")) { throw "The Mono realm didn't start on $realmUrl (see $work\realm.log)" }

    Write-Host "Running the scripted players ..." -ForegroundColor Cyan
    dotnet run --project (Join-Path $PSScriptRoot "Myria.Mono.Smoke.csproj") -- $authUrl $realmUrl "mono-smoke"
    $exitCode = $LASTEXITCODE

    $problems = Get-ChildItem $work -Filter "*.log" | Select-String -Pattern "fail:|crit:|Unhandled exception"
    if ($problems) {
        Write-Host "`nServer log problems:" -ForegroundColor Yellow
        $problems | ForEach-Object { Write-Host "  $($_.Filename): $($_.Line)" }
        $exitCode = 1
    }
}
finally {
    $procs | Where-Object { $_ -and -not $_.HasExited } | ForEach-Object { Stop-Process -Id $_.Id -Force }
    if ($exitCode -ne 0 -or $Keep) { Write-Host "Logs and databases kept in $work" -ForegroundColor Yellow }
    else { Start-Sleep -Milliseconds 500; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($exitCode -eq 0) { Write-Host "SMOKE OK" -ForegroundColor Green } else { Write-Host "SMOKE FAILED" -ForegroundColor Red }
exit $exitCode
