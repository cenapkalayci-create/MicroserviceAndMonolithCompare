#requires -Version 5.1
$ErrorActionPreference = 'Stop'
Write-Host "=== MikroTez: GecisKayit icin indeks + istatistik ==="
Write-Host "(Veri zaten DT_TEZ.GecisKayit icinde olmali)"
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet run --project tools/MikroTez.DataSeeder/MikroTez.DataSeeder.csproj -c Release
} finally {
    Pop-Location
}
