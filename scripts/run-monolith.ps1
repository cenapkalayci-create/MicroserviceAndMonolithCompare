#requires -Version 5.1
$ErrorActionPreference = 'Stop'
Write-Host "Monolith API baslatiliyor: http://localhost:5000"
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet run --project src/Monolith/MikroTez.Monolith.Api/MikroTez.Monolith.Api.csproj -c Release --no-launch-profile --urls http://localhost:5000
} finally {
    Pop-Location
}
