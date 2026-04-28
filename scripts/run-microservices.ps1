#requires -Version 5.1
param(
    [switch]$Scale  # 2 QueryService instance ile horizontal scaling demosu
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

$services = @(
    @{ Name='Cache';       Path='src/Microservices/MikroTez.CacheService/MikroTez.CacheService.csproj';               Url='http://localhost:5103' },
    @{ Name='Query';       Path='src/Microservices/MikroTez.QueryService/MikroTez.QueryService.csproj';               Url='http://localhost:5101' },
    @{ Name='Aggregation'; Path='src/Microservices/MikroTez.AggregationService/MikroTez.AggregationService.csproj';   Url='http://localhost:5102' },
    @{ Name='Gateway';     Path='src/Microservices/MikroTez.Gateway/MikroTez.Gateway.csproj';                         Url='http://localhost:5100' }
)
if ($Scale) {
    $services = ,@{ Name='Cache';       Path='src/Microservices/MikroTez.CacheService/MikroTez.CacheService.csproj';               Url='http://localhost:5103' } +
                 @{ Name='Query-1';     Path='src/Microservices/MikroTez.QueryService/MikroTez.QueryService.csproj';               Url='http://localhost:5101' } +
                 @{ Name='Query-2';     Path='src/Microservices/MikroTez.QueryService/MikroTez.QueryService.csproj';               Url='http://localhost:5111' } +
                 @{ Name='Aggregation'; Path='src/Microservices/MikroTez.AggregationService/MikroTez.AggregationService.csproj';   Url='http://localhost:5102' } +
                 @{ Name='Gateway';     Path='src/Microservices/MikroTez.Gateway/MikroTez.Gateway.csproj';                         Url='http://localhost:5100' }
}

Write-Host "Mikroservisler ayri pencerelerde baslatiliyor$(if ($Scale) {' (SCALE: 2 QueryService instance)'})..."
foreach ($s in $services) {
    $proj = Join-Path $root $s.Path
    $title = "MikroTez.$($s.Name) - $($s.Url)"
    $cmd   = "title $title & dotnet run --project `"$proj`" -c Release --no-launch-profile --urls $($s.Url)"
    Start-Process -FilePath cmd.exe -ArgumentList '/k', $cmd | Out-Null
    Write-Host "  -> $($s.Name) ($($s.Url))"
    Start-Sleep -Milliseconds 800
}
Write-Host "`nGateway: http://localhost:5100"
Write-Host "Ornek: http://localhost:5100/api/gecisler/123"
