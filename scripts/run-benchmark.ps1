#requires -Version 5.1
param(
    [ValidateSet('monolith','microservices','both')]
    [string]$Target = 'both',
    [switch]$NoCompare
)
$ErrorActionPreference = 'Stop'

function Test-Port([string]$h, [int]$p) {
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $task = $tcp.ConnectAsync($h, $p)
        if ($task.Wait(2000)) { $tcp.Close(); return $true }
        $tcp.Close(); return $false
    } catch { return $false }
}

Push-Location (Join-Path $PSScriptRoot '..')
try {
    $monoOk = $true; $microOk = $true

    if ($Target -in 'monolith','both') {
        if (Test-Port 'localhost' 5000) {
            Write-Host "=== Benchmark: MONOLITH (http://localhost:5000) ===" -ForegroundColor Cyan
            dotnet run --project tests/MikroTez.LoadTests/MikroTez.LoadTests.csproj -c Release -- monolith
            if ($LASTEXITCODE -ne 0) { $monoOk = $false }
        } else {
            Write-Warning "Monolith API (localhost:5000) ayakta degil. Atlandi."
            Write-Warning "  -> Once: ./scripts/run-monolith.ps1"
            $monoOk = $false
        }
    }

    if ($Target -in 'microservices','both') {
        if ((Test-Port 'localhost' 5100) -and (Test-Port 'localhost' 5101) -and
            (Test-Port 'localhost' 5102) -and (Test-Port 'localhost' 5103)) {
            Write-Host "`n=== Benchmark: MICROSERVICES (http://localhost:5100) ===" -ForegroundColor Cyan
            dotnet run --project tests/MikroTez.LoadTests/MikroTez.LoadTests.csproj -c Release -- microservices
            if ($LASTEXITCODE -ne 0) { $microOk = $false }
        } else {
            Write-Warning "Microservices stack tam ayakta degil (5100/5101/5102/5103 portlarindan biri kapali). Atlandi."
            Write-Warning "  -> Once: ./scripts/run-microservices.ps1"
            $microOk = $false
        }
    }

    Write-Host "`nRaporlar: tests/MikroTez.LoadTests/reports/"

    if (-not $NoCompare -and $Target -eq 'both' -and $monoOk -and $microOk) {
        Write-Host "`n=== Karsilastirma raporu olusturuluyor ===" -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot 'compare-results.ps1')
    }
} finally {
    Pop-Location
}
