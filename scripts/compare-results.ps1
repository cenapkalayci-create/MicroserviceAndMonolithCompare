#requires -Version 5.1
<#
.SYNOPSIS
  Son monolith ve microservices benchmark sonuclarini yan yana karsilastirir.
.DESCRIPTION
  tests/MikroTez.LoadTests/reports altindaki en yeni monolith-* ve
  microservices-* klasorlerini bulur, summary.csv dosyalarini okuyup
  Markdown + HTML formatinda karsilastirma raporu uretir.
#>
param(
    [string]$ReportRoot = (Join-Path $PSScriptRoot '..\tests\MikroTez.LoadTests\reports'),
    [string]$MonolithDir,
    [string]$MicroservicesDir,
    [switch]$Open
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $ReportRoot)) {
    Write-Error "Rapor klasoru yok: $ReportRoot. Once benchmark calistirin."
}

function Find-LatestRun([string]$root, [string]$prefix) {
    Get-ChildItem -Path $root -Directory -Filter "$prefix-*" -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName 'summary.csv') } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
}

if (-not $MonolithDir)     { $MonolithDir     = (Find-LatestRun $ReportRoot 'monolith').FullName }
if (-not $MicroservicesDir){ $MicroservicesDir= (Find-LatestRun $ReportRoot 'microservices').FullName }

if (-not $MonolithDir -or -not (Test-Path (Join-Path $MonolithDir 'summary.csv'))) {
    Write-Error "Monolith summary.csv bulunamadi. Once: ./scripts/run-benchmark.ps1 -Target monolith"
}
if (-not $MicroservicesDir -or -not (Test-Path (Join-Path $MicroservicesDir 'summary.csv'))) {
    Write-Error "Microservices summary.csv bulunamadi. Once: ./scripts/run-benchmark.ps1 -Target microservices"
}

Write-Host "Monolith     : $MonolithDir"
Write-Host "Microservices: $MicroservicesDir"

$mono  = Import-Csv (Join-Path $MonolithDir      'summary.csv')
$micro = Import-Csv (Join-Path $MicroservicesDir 'summary.csv')

# meta.json (sistem + DB + CPU/RAM ozetleri) - eski kosular icin yoksa null
function Read-Meta($dir) {
    $p = Join-Path $dir 'meta.json'
    if (Test-Path $p) { return Get-Content $p -Raw | ConvertFrom-Json }
    return $null
}
$monoMeta  = Read-Meta $MonolithDir
$microMeta = Read-Meta $MicroservicesDir

$senaryoIsimleri = @{
    'S1_point_lookup' = 'S1 Point lookup'
    'S2_range_query'  = 'S2 Range query'
    'S3_aggregation'  = 'S3 Aggregation'
    'S4_mixed'        = 'S4 Mixed'
    'S5_cache_stress' = 'S5 Cache stress'
}

function Fark([double]$mono, [double]$micro) {
    if ($mono -le 0) { return 'n/a' }
    $delta = $micro - $mono
    $pct   = ($delta / $mono) * 100.0
    $isaret = if ($delta -ge 0) { '+' } else { '' }
    return ('{0}{1:F2} ms ({2}{3:F1}%)' -f $isaret, $delta, $isaret, $pct)
}

$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$mdPath   = Join-Path $ReportRoot "karsilastirma-$timestamp.md"
$htmlPath = Join-Path $ReportRoot "karsilastirma-$timestamp.html"

# --- Markdown ---
$md = @()
$md += "# MikroTez - Monolith vs Microservices Karsilastirma"
$md += ''
$md += "- Tarih: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
$md += "- Monolith klasoru: ``$MonolithDir``"
$md += "- Microservices klasoru: ``$MicroservicesDir``"
$md += ''

if ($monoMeta -and $microMeta) {
    $md += '## Test Ortami'
    $md += ''
    $md += '| Bilgi | Deger |'
    $md += '|-------|-------|'
    $md += "| Makine | $($monoMeta.sistem.machineName) |"
    $md += "| OS | $($monoMeta.sistem.os) |"
    $md += "| CPU cekirdek | $($monoMeta.sistem.cpuCount) |"
    $ramMb = if ([long]$monoMeta.sistem.toplamRamMb -gt 0) { $monoMeta.sistem.toplamRamMb } else { $microMeta.sistem.toplamRamMb }
    $md += "| Toplam RAM | $ramMb MB |"
    $md += "| .NET surumu | $($monoMeta.sistem.dotnetVersion) |"
    $md += ''
    $md += '## Veri Ozeti (DT_TEZ.GecisKayit)'
    $md += ''
    $md += '| Metrik | Deger |'
    $md += '|--------|-------|'
    $md += "| Toplam kayit | {0:N0} |" -f [long]$monoMeta.db.toplamKayit
    $md += "| Distinct PersonelID | {0:N0} |" -f [int]$monoMeta.db.distinctPersonel
    $md += "| Distinct TerminalNo | {0:N0} |" -f [int]$monoMeta.db.distinctTerminal
    $md += "| Tarih araligi | $($monoMeta.db.minTarih) ... $($monoMeta.db.maxTarih) |"
    $md += "| MaxSiraNo | {0:N0} |" -f [int]$monoMeta.db.maxSiraNo
    $md += ''
    $md += '## Sistem Kullanimi (kosu boyunca, izlenen surecler)'
    $md += ''
    $md += '| Mimari | Test suresi | Ort CPU | Max CPU | Ort RAM | Max RAM | Izlenen surecler |'
    $md += '|--------|------------:|--------:|--------:|--------:|--------:|------------------|'
    $monoSurecler  = ($monoMeta.izlenenSurecler  | ForEach-Object { "$($_.ProcessName)#$($_.pid)" }) -join ', '
    $microSurecler = ($microMeta.izlenenSurecler | ForEach-Object { "$($_.ProcessName)#$($_.pid)" }) -join ', '
    $md += "| Monolith      | {0:F0} sn | %{1:F1} | %{2:F1} | {3:F0} MB | {4:F0} MB | $monoSurecler |" -f `
        [double]$monoMeta.sureSn,  [double]$monoMeta.kullanim.ortalamaCpuYuzde, [double]$monoMeta.kullanim.maxCpuYuzde,
        [double]$monoMeta.kullanim.ortalamaRamMb, [double]$monoMeta.kullanim.maxRamMb
    $md += "| Microservices | {0:F0} sn | %{1:F1} | %{2:F1} | {3:F0} MB | {4:F0} MB | $microSurecler |" -f `
        [double]$microMeta.sureSn, [double]$microMeta.kullanim.ortalamaCpuYuzde, [double]$microMeta.kullanim.maxCpuYuzde,
        [double]$microMeta.kullanim.ortalamaRamMb, [double]$microMeta.kullanim.maxRamMb
    $md += ''
    $md += '> Not: CPU yuzdeleri tum cekirdekler uzerinden hesaplanmistir (toplam mantiksal cekirdek = 100%). RAM = ilgili sureclerin WorkingSet64 toplami.'
    $md += ''
}

$md += '## Latency (P50 / P95 / P99) - daha kucuk daha iyi'
$md += ''
$md += '| Senaryo | Mono P50 | Micro P50 | Fark | Mono P95 | Micro P95 | Fark | Mono P99 | Micro P99 | Fark |'
$md += '|---------|---------:|----------:|-----:|---------:|----------:|-----:|---------:|----------:|-----:|'

foreach ($mRow in $mono) {
    $sn = $mRow.scenario
    $msRow = $micro | Where-Object { $_.scenario -eq $sn } | Select-Object -First 1
    if (-not $msRow) { continue }
    $disp = $senaryoIsimleri[$sn]; if (-not $disp) { $disp = $sn }
    $md += '| {0} | {1:F2} | {2:F2} | {3} | {4:F2} | {5:F2} | {6} | {7:F2} | {8:F2} | {9} |' -f `
        $disp,
        [double]$mRow.p50_ms, [double]$msRow.p50_ms, (Fark ([double]$mRow.p50_ms) ([double]$msRow.p50_ms)),
        [double]$mRow.p95_ms, [double]$msRow.p95_ms, (Fark ([double]$mRow.p95_ms) ([double]$msRow.p95_ms)),
        [double]$mRow.p99_ms, [double]$msRow.p99_ms, (Fark ([double]$mRow.p99_ms) ([double]$msRow.p99_ms))
}

$md += ''
$md += '## Throughput & Hata - RPS daha buyuk, fail daha kucuk daha iyi'
$md += ''
$md += '| Senaryo | Mono RPS | Micro RPS | Mono OK | Micro OK | Mono Fail | Micro Fail |'
$md += '|---------|---------:|----------:|--------:|---------:|----------:|-----------:|'

foreach ($mRow in $mono) {
    $sn = $mRow.scenario
    $msRow = $micro | Where-Object { $_.scenario -eq $sn } | Select-Object -First 1
    if (-not $msRow) { continue }
    $disp = $senaryoIsimleri[$sn]; if (-not $disp) { $disp = $sn }
    $md += '| {0} | {1:F2} | {2:F2} | {3} | {4} | {5} | {6} |' -f `
        $disp,
        [double]$mRow.rps, [double]$msRow.rps,
        $mRow.ok, $msRow.ok, $mRow.fail, $msRow.fail
}

$md += ''
$md += '## Yorum'
$md += ''
$md += '- **P50 farki**: tipik istek icin (orta sira) gecikme. Mikroservisin Gateway + extra HTTP hop maliyeti burada gorunur.'
$md += '- **P95 / P99 farki**: kotumser senaryolar (en yavas %5 / %1 istek). HTTP hop varyansi burada daha belirgin olur.'
$md += '- **S5 (Cache stress)**: monolitte in-proc IMemoryCache, mikroserviste Cache servisi (HTTP). Bu senaryoda fark en buyuk olur - bilincli mimari trade-off.'
$md += '- **S3 (Aggregation)**: I/O ve DB-bound. Iki mimari de ayni DB''ye gittigi icin fark kuculur.'
$md += '- **Negatif fark**: mikroservisin daha hizli oldugu durum. Genelde Dapper vs EF Core farkindan kaynaklanir (Query/Aggregation servisleri Dapper kullaniyor).'
$md += ''
$md += '## Ham CSV''ler'
$md += ''
$md += "- ``$(Join-Path $MonolithDir      'summary.csv')``"
$md += "- ``$(Join-Path $MicroservicesDir 'summary.csv')``"

$md -join "`r`n" | Out-File -FilePath $mdPath -Encoding utf8

# --- HTML ---
function Html-Row($mRow, $msRow) {
    $sn = $mRow.scenario
    $disp = $senaryoIsimleri[$sn]; if (-not $disp) { $disp = $sn }
    $row = "<tr><td>$disp</td>"
    foreach ($metric in 'p50_ms','p95_ms','p99_ms','rps') {
        $a = [double]$mRow.$metric
        $b = [double]$msRow.$metric
        $delta = $b - $a
        $cls = if ($metric -eq 'rps') {
            if ($delta -ge 0) { 'good' } else { 'bad' }
        } else {
            if ($delta -le 0) { 'good' } else { 'bad' }
        }
        $row += '<td class="num">{0:F2}</td><td class="num">{1:F2}</td><td class="num {2}">{3}</td>' -f $a, $b, $cls, (Fark $a $b)
    }
    $row += "<td class='num'>$($mRow.ok)</td><td class='num'>$($msRow.ok)</td>"
    $row += "<td class='num'>$($mRow.fail)</td><td class='num'>$($msRow.fail)</td></tr>"
    return $row
}

$rowsHtml = ''
foreach ($mRow in $mono) {
    $msRow = $micro | Where-Object { $_.scenario -eq $mRow.scenario } | Select-Object -First 1
    if (-not $msRow) { continue }
    $rowsHtml += (Html-Row $mRow $msRow) + "`r`n"
}

$metaHtml = ''
if ($monoMeta -and $microMeta) {
    $monoSurecler  = ($monoMeta.izlenenSurecler  | ForEach-Object { "$($_.ProcessName)#$($_.pid)" }) -join ', '
    $microSurecler = ($microMeta.izlenenSurecler | ForEach-Object { "$($_.ProcessName)#$($_.pid)" }) -join ', '
    $metaHtml = @"
  <h2>Test Ortami</h2>
  <table>
    <tr><th>Makine</th><td>$($monoMeta.sistem.machineName)</td>
        <th>OS</th><td>$($monoMeta.sistem.os)</td></tr>
    <tr><th>CPU cekirdek</th><td>$($monoMeta.sistem.cpuCount)</td>
        <th>Toplam RAM</th><td>$(if ([long]$monoMeta.sistem.toplamRamMb -gt 0) { $monoMeta.sistem.toplamRamMb } else { $microMeta.sistem.toplamRamMb }) MB</td></tr>
    <tr><th>.NET surumu</th><td>$($monoMeta.sistem.dotnetVersion)</td>
        <th>64-bit</th><td>$($monoMeta.sistem.is64Bit)</td></tr>
  </table>

  <h2>Veri Ozeti - DT_TEZ.GecisKayit</h2>
  <table>
    <tr><th>Toplam kayit</th><td class="num">$([long]$monoMeta.db.toplamKayit | ForEach-Object { '{0:N0}' -f $_ })</td>
        <th>Distinct PersonelID</th><td class="num">$([int]$monoMeta.db.distinctPersonel | ForEach-Object { '{0:N0}' -f $_ })</td></tr>
    <tr><th>Distinct TerminalNo</th><td class="num">$([int]$monoMeta.db.distinctTerminal)</td>
        <th>MaxSiraNo</th><td class="num">$([int]$monoMeta.db.maxSiraNo | ForEach-Object { '{0:N0}' -f $_ })</td></tr>
    <tr><th>Tarih araligi</th><td colspan="3">$($monoMeta.db.minTarih) ... $($monoMeta.db.maxTarih)</td></tr>
  </table>

  <h2>Sistem Kullanimi (kosu boyunca)</h2>
  <table>
    <thead>
      <tr><th>Mimari</th><th>Test suresi</th><th>Ort CPU</th><th>Max CPU</th><th>Ort RAM</th><th>Max RAM</th><th>Izlenen surecler</th></tr>
    </thead>
    <tbody>
      <tr><td>Monolith</td>
          <td class="num">$([math]::Round($monoMeta.sureSn, 0)) sn</td>
          <td class="num">%$([math]::Round($monoMeta.kullanim.ortalamaCpuYuzde, 1))</td>
          <td class="num">%$([math]::Round($monoMeta.kullanim.maxCpuYuzde, 1))</td>
          <td class="num">$([math]::Round($monoMeta.kullanim.ortalamaRamMb, 0)) MB</td>
          <td class="num">$([math]::Round($monoMeta.kullanim.maxRamMb, 0)) MB</td>
          <td>$monoSurecler</td></tr>
      <tr><td>Microservices</td>
          <td class="num">$([math]::Round($microMeta.sureSn, 0)) sn</td>
          <td class="num">%$([math]::Round($microMeta.kullanim.ortalamaCpuYuzde, 1))</td>
          <td class="num">%$([math]::Round($microMeta.kullanim.maxCpuYuzde, 1))</td>
          <td class="num">$([math]::Round($microMeta.kullanim.ortalamaRamMb, 0)) MB</td>
          <td class="num">$([math]::Round($microMeta.kullanim.maxRamMb, 0)) MB</td>
          <td>$microSurecler</td></tr>
    </tbody>
  </table>
  <div class="legend">CPU yuzdeleri tum cekirdekler uzerinden (toplam mantiksal cekirdek = 100%). RAM = ilgili sureclerin WorkingSet64 toplami. Detayli zaman serisi: <code>process-stats.csv</code></div>

  <h2>Performans Karsilastirmasi</h2>
"@
}

$html = @"
<!doctype html>
<html lang="tr">
<head>
  <meta charset="utf-8">
  <title>MikroTez - Monolith vs Microservices</title>
  <style>
    body { font-family: -apple-system, Segoe UI, Roboto, Arial, sans-serif; margin: 24px; color: #222; }
    h1 { margin-bottom: 4px; }
    h2 { margin-top: 28px; font-size: 17px; border-bottom: 1px solid #eee; padding-bottom: 6px; }
    .meta { color: #666; font-size: 13px; margin-bottom: 24px; }
    table { border-collapse: collapse; width: 100%; margin-bottom: 24px; font-size: 13px; }
    th, td { border: 1px solid #ddd; padding: 8px 10px; text-align: left; }
    th { background: #f5f5f5; }
    td.num { text-align: right; font-variant-numeric: tabular-nums; }
    td.good { color: #1a7f37; font-weight: 600; }
    td.bad  { color: #cf222e; font-weight: 600; }
    .legend { font-size: 12px; color: #555; margin-top: 8px; }
    code { background: #f0f0f0; padding: 1px 4px; border-radius: 3px; }
  </style>
</head>
<body>
  <h1>MikroTez - Monolith vs Microservices</h1>
  <div class="meta">
    <div>Tarih: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')</div>
    <div>Monolith: <code>$MonolithDir</code></div>
    <div>Microservices: <code>$MicroservicesDir</code></div>
  </div>

$metaHtml

  <table>
    <thead>
      <tr>
        <th rowspan="2">Senaryo</th>
        <th colspan="3">P50 (ms)</th>
        <th colspan="3">P95 (ms)</th>
        <th colspan="3">P99 (ms)</th>
        <th colspan="3">RPS</th>
        <th colspan="2">OK</th>
        <th colspan="2">Fail</th>
      </tr>
      <tr>
        <th>Mono</th><th>Micro</th><th>Fark</th>
        <th>Mono</th><th>Micro</th><th>Fark</th>
        <th>Mono</th><th>Micro</th><th>Fark</th>
        <th>Mono</th><th>Micro</th><th>Fark</th>
        <th>Mono</th><th>Micro</th>
        <th>Mono</th><th>Micro</th>
      </tr>
    </thead>
    <tbody>
$rowsHtml
    </tbody>
  </table>

  <div class="legend">
    <strong>Yesil</strong> = mikroservisin daha iyi oldugu metrik (latency'de daha dusuk, RPS'de daha yuksek).
    <strong>Kirmizi</strong> = monolitin daha iyi oldugu metrik. Tipik beklenti: latency'de monolit kazanir (HTTP hop maliyeti),
    RPS'de yakindir, S5'te (Cache stress) fark belirgindir.
  </div>
</body>
</html>
"@

$html | Out-File -FilePath $htmlPath -Encoding utf8

Write-Host ''
Write-Host "Markdown: $mdPath"
Write-Host "HTML    : $htmlPath"

if ($Open) {
    Start-Process $htmlPath
}
