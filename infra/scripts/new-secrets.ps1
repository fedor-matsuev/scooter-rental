<#
  Creates DB passwords (files in infra/secrets, git-ignored) and stores the connection strings
  in the application's dotnet user-secrets. Run from the repository root:

      powershell -ExecutionPolicy Bypass -File infra\scripts\new-secrets.ps1

  Works in Windows PowerShell 5.1 and PowerShell 7. The file is deliberately ASCII-only:
  Windows PowerShell 5.1 reads a BOM-less file in the ANSI code page and breaks on UTF-8 text.

  A repeated run does NOT overwrite existing passwords (they would diverge from the already created DB).
  To start from scratch: docker compose -f infra/compose.yaml down -v; delete infra\secrets\*.txt; run again.
#>
$ErrorActionPreference = 'Stop'

function New-Secret {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    # base64url: no characters that break a connection string (; = ' ")
    return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

$dir = Join-Path $PSScriptRoot '..\secrets'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$utf8NoBom = New-Object Text.UTF8Encoding $false

$secrets = @{}
foreach ($name in 'pg_superuser', 'pg_app', 'pg_migrator') {
    $path = Join-Path $dir "$name.txt"
    if (-not (Test-Path $path)) {
        # no BOM and no trailing newline - otherwise the password would not match
        [IO.File]::WriteAllText($path, (New-Secret), $utf8NoBom)
        Write-Host "created $name"
    } else {
        Write-Host "$name already exists - left untouched"
    }
    $secrets[$name] = [IO.File]::ReadAllText($path)
}

$project = 'src/ScooterRental.Api'
$common = 'Host=10.8.0.1;Port=5432;Database=scooter;SSL Mode=Prefer;Timeout=5;Command Timeout=15'
dotnet user-secrets set 'ConnectionStrings:App' "$common;Username=scooter_app;Password=$($secrets['pg_app'])" --project $project
dotnet user-secrets set 'ConnectionStrings:Migrator' "$common;Username=scooter_migrator;Password=$($secrets['pg_migrator'])" --project $project

Write-Host ""
Write-Host "Done. Passwords are in infra\secrets (do not commit) and in the app's user-secrets."
