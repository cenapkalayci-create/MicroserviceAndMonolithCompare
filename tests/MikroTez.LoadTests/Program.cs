using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using NBomber.Contracts.Stats;
using NBomber.CSharp;
using NBomber.Http.CSharp;

var hedefArg = args.Length > 0 ? args[0].ToLowerInvariant() : "monolith";
var profilArg = args.Length > 1 ? args[1].ToLowerInvariant() : "full";
var baseUrl = hedefArg switch
{
    "monolith" or "mono"               => "http://localhost:5000",
    "microservices" or "micro" or "ms" => "http://localhost:5100",
    _ => args[0]
};
var etiket = hedefArg switch
{
    "monolith" or "mono"               => "monolith",
    "microservices" or "micro" or "ms" => "microservices",
    _ => "custom"
};

// Yuk profili: full (saturation, mimari farki ariyorsa) veya light (clean baseline, hop maliyetini gormeye)
var (s1Rate, s2Rate, s3Rate, s4Peak, s5Rate, kosuSure) = profilArg switch
{
    "light"  => (50,   20, 10, 100, 100, TimeSpan.FromSeconds(45)),
    "scale"  => (1200, 50, 10, 200, 300, TimeSpan.FromSeconds(45)),  // S1-stress (horizontal scale demosu)
    _        => (200, 100, 30, 300, 500, TimeSpan.FromMinutes(1)),
};
if (profilArg is "light" or "scale") etiket = etiket + "-" + profilArg;
Console.WriteLine($"Profil: {profilArg}  (S1={s1Rate}, S2={s2Rate}, S3={s3Rate}, S4_peak={s4Peak}, S5={s5Rate}, sure={kosuSure})");

const string ConnStr =
    "Server=localhost\\SQLEXPRESS;Database=DT_TEZ;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=15;";

Console.WriteLine($"Hedef: {baseUrl} ({etiket})");

if (!await PortAcikMi(baseUrl))
{
    Console.WriteLine($"HATA: {baseUrl} bagli degil. Once ilgili API'yi calistirin.");
    Console.WriteLine(etiket == "monolith"
        ? "  -> ./scripts/run-monolith.ps1"
        : "  -> ./scripts/run-microservices.ps1");
    Environment.Exit(2);
}

Console.WriteLine("DB'den DB istatistikleri ve ornek veriler okunuyor...");

int[] personelIdler;
int[] terminalNolar;
int maxSiraNo;
long toplamKayit;
DateTime? minTarih, maxTarih;
int distinctPersonel, distinctTerminal;

await using (var conn = new SqlConnection(ConnStr))
{
    await conn.OpenAsync();
    personelIdler = await ScalarArray(conn,
        "SELECT TOP 200 PersonelID FROM GecisKayit WITH (NOLOCK) WHERE PersonelID IS NOT NULL GROUP BY PersonelID ORDER BY COUNT(*) DESC;");
    terminalNolar = await ScalarArray(conn,
        "SELECT DISTINCT TerminalNo FROM GecisKayit WITH (NOLOCK) WHERE TerminalNo IS NOT NULL;");
    await using (var cmd = conn.CreateCommand())
    {
        cmd.CommandText = @"
            SELECT
              COUNT_BIG(*),
              MIN(Tarih), MAX(Tarih),
              COUNT(DISTINCT PersonelID),
              COUNT(DISTINCT TerminalNo),
              ISNULL(MAX(SiraNo), 0)
            FROM GecisKayit WITH (NOLOCK);";
        cmd.CommandTimeout = 120;
        await using var rdr = await cmd.ExecuteReaderAsync();
        await rdr.ReadAsync();
        toplamKayit       = rdr.GetInt64(0);
        minTarih          = rdr.IsDBNull(1) ? null : rdr.GetDateTime(1);
        maxTarih          = rdr.IsDBNull(2) ? null : rdr.GetDateTime(2);
        distinctPersonel  = rdr.GetInt32(3);
        distinctTerminal  = rdr.GetInt32(4);
        maxSiraNo         = rdr.GetInt32(5);
    }
}

Console.WriteLine($"GecisKayit: {toplamKayit:N0} satir, {distinctPersonel:N0} personel, {distinctTerminal:N0} terminal");
Console.WriteLine($"Tarih araligi: {minTarih:yyyy-MM-dd} ... {maxTarih:yyyy-MM-dd}, MaxSiraNo: {maxSiraNo:N0}");
if (personelIdler.Length == 0 || terminalNolar.Length == 0 || maxSiraNo == 0)
{
    Console.WriteLine("DB bos veya eksik - benchmark atlandi.");
    return;
}

var rng = new Random(42);

// Windows'ta ephemeral port tukenmesini (WSAENOBUFS) onlemek icin
// keep-alive ile baglanti havuzlama. Ayni 256 baglanti tekrar tekrar kullanilir.
var handler = new SocketsHttpHandler
{
    PooledConnectionLifetime  = TimeSpan.FromMinutes(10),
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer   = 256,
    AutomaticDecompression    = DecompressionMethods.None,
    UseProxy                  = false,
    ConnectTimeout            = TimeSpan.FromSeconds(10),
    EnableMultipleHttp2Connections = false
};
var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.ConnectionClose = false;
http.DefaultRequestHeaders.Connection.Add("keep-alive");

// S1: Point lookup (random SiraNo)
var s1 = Scenario.Create("S1_point_lookup", async ctx =>
{
    var id = rng.Next(1, maxSiraNo + 1);
    var req = Http.CreateRequest("GET", $"{baseUrl}/api/gecisler/{id}");
    return await Http.Send(http, req);
})
.WithLoadSimulations(Simulation.Inject(rate: s1Rate, interval: TimeSpan.FromSeconds(1), during: kosuSure));

// S2: Range query (personel + 30 gun)
var s2 = Scenario.Create("S2_range_query", async ctx =>
{
    var pid = personelIdler[rng.Next(personelIdler.Length)];
    var bitis = DateTime.Now;
    var baslangic = bitis.AddDays(-30);
    var url = $"{baseUrl}/api/gecisler/personel/{pid}?baslangic={baslangic:yyyy-MM-ddTHH:mm:ss}&bitis={bitis:yyyy-MM-ddTHH:mm:ss}&sayfa=1&boyut=50";
    var req = Http.CreateRequest("GET", url);
    return await Http.Send(http, req);
})
.WithLoadSimulations(Simulation.Inject(rate: s2Rate, interval: TimeSpan.FromSeconds(1), during: kosuSure));

// S3: Aggregation (gunluk 90 gun)
var s3 = Scenario.Create("S3_aggregation", async ctx =>
{
    var bitis = DateTime.Now.AddDays(-rng.Next(0, 200));
    var baslangic = bitis.AddDays(-90);
    var url = $"{baseUrl}/api/istatistik/gunluk?baslangic={baslangic:yyyy-MM-ddTHH:mm:ss}&bitis={bitis:yyyy-MM-ddTHH:mm:ss}";
    var req = Http.CreateRequest("GET", url);
    return await Http.Send(http, req);
})
.WithLoadSimulations(Simulation.Inject(rate: s3Rate, interval: TimeSpan.FromSeconds(1), during: kosuSure));

// S4: Mixed workload
var s4 = Scenario.Create("S4_mixed", async ctx =>
{
    var r = rng.NextDouble();
    HttpRequestMessage req;
    if (r < 0.60)
    {
        var id = rng.Next(1, maxSiraNo + 1);
        req = Http.CreateRequest("GET", $"{baseUrl}/api/gecisler/{id}");
    }
    else if (r < 0.90)
    {
        var pid = personelIdler[rng.Next(personelIdler.Length)];
        var bitis = DateTime.Now;
        var baslangic = bitis.AddDays(-30);
        req = Http.CreateRequest("GET",
            $"{baseUrl}/api/gecisler/personel/{pid}?baslangic={baslangic:yyyy-MM-ddTHH:mm:ss}&bitis={bitis:yyyy-MM-ddTHH:mm:ss}&sayfa=1&boyut=50");
    }
    else
    {
        var bitis = DateTime.Now;
        var baslangic = bitis.AddDays(-30);
        req = Http.CreateRequest("GET",
            $"{baseUrl}/api/istatistik/gunluk?baslangic={baslangic:yyyy-MM-ddTHH:mm:ss}&bitis={bitis:yyyy-MM-ddTHH:mm:ss}");
    }
    return await Http.Send(http, req);
})
.WithLoadSimulations(
    Simulation.RampingInject(rate: s4Peak, interval: TimeSpan.FromSeconds(1), during: TimeSpan.FromSeconds(30)),
    Simulation.Inject(rate: s4Peak, interval: TimeSpan.FromSeconds(1), during: kosuSure)
);

// S5: Cache stress — ilk 50 sicak personel
var sicakPersoneller = personelIdler.Take(Math.Min(50, personelIdler.Length)).ToArray();
var s5 = Scenario.Create("S5_cache_stress", async ctx =>
{
    var pid = sicakPersoneller[rng.Next(sicakPersoneller.Length)];
    var req = Http.CreateRequest("GET", $"{baseUrl}/api/gecisler/son-gecis/{pid}");
    return await Http.Send(http, req);
})
.WithLoadSimulations(Simulation.Inject(rate: s5Rate, interval: TimeSpan.FromSeconds(1), during: kosuSure));

var reportDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "reports", $"{etiket}-{DateTime.Now:yyyyMMdd-HHmmss}");
Directory.CreateDirectory(reportDir);

// Hedef portlari dinleyen API ve mikroservis sureclerini bul
var hedefPortlar = etiket.StartsWith("monolith")
    ? new[] { 5000 }
    : new[] { 5100, 5101, 5102, 5103 };
var apiPidleri = HedefPidleriBul(hedefPortlar);
var izlenenSurecler = apiPidleri.Select(pid =>
{
    try { return Process.GetProcessById(pid); } catch { return null; }
}).Where(p => p is not null).Cast<Process>().ToList();
// SQL Server (lokal) sureclerini de ekle
foreach (var p in Process.GetProcessesByName("sqlservr")) izlenenSurecler.Add(p);

Console.WriteLine($"Izleniyor: {izlenenSurecler.Count} surec ({string.Join(", ", izlenenSurecler.Select(p => $"{p.ProcessName}#{p.Id}"))})");

// Arka planda CPU/RAM ornekleme (her 2 sn)
var processStatsPath = Path.Combine(reportDir, "process-stats.csv");
var procSw = new StreamWriter(processStatsPath);
procSw.WriteLine("zaman,surec,pid,cpu_percent,working_set_mb");
var ornekIptal = new CancellationTokenSource();
var ornekTask = OrnekBaslatAsync(izlenenSurecler, procSw, ornekIptal.Token);

var basladi = DateTime.Now;
var stats = NBomberRunner
    .RegisterScenarios(s1, s2, s3, s4, s5)
    .WithTestSuite("MikroTez")
    .WithTestName(etiket)
    .WithReportFolder(reportDir)
    .WithReportFormats(ReportFormat.Html, ReportFormat.Txt, ReportFormat.Csv)
    .Run();
var bitti = DateTime.Now;

ornekIptal.Cancel();
try { await ornekTask; } catch { }
procSw.Flush();
procSw.Dispose();   // Onemli: ProcessOzetleHesapla bu dosyayi okuyacak.

// summary.csv -> karsilastirma-raporu icin sade format
var summaryPath = Path.Combine(reportDir, "summary.csv");
using (var sw = new StreamWriter(summaryPath))
{
    sw.WriteLine("scenario,ok,fail,rps,p50_ms,p75_ms,p95_ms,p99_ms,max_ms,min_ms,mean_ms");
    foreach (var sc in stats.ScenarioStats)
    {
        var l = sc.Ok.Latency;
        var inv = CultureInfo.InvariantCulture;
        sw.WriteLine(string.Join(',', new[]
        {
            sc.ScenarioName,
            sc.Ok.Request.Count.ToString(inv),
            sc.Fail.Request.Count.ToString(inv),
            sc.Ok.Request.RPS.ToString("F2", inv),
            l.Percent50.ToString("F2", inv),
            l.Percent75.ToString("F2", inv),
            l.Percent95.ToString("F2", inv),
            l.Percent99.ToString("F2", inv),
            l.MaxMs.ToString("F2", inv),
            l.MinMs.ToString("F2", inv),
            l.MeanMs.ToString("F2", inv),
        }));
    }
}

// process-stats.csv'den ortalama / max degerleri ozetle
var (ortCpu, maxCpu, ortRamMb, maxRamMb) = ProcessOzetleHesapla(processStatsPath);

// meta.json — tum sistem ve DB bilgisi karsilastirma raporu icin
var meta = new
{
    etiket,
    baseUrl,
    basladi = basladi.ToString("o"),
    bitti = bitti.ToString("o"),
    sureSn = (bitti - basladi).TotalSeconds,
    db = new
    {
        toplamKayit,
        distinctPersonel,
        distinctTerminal,
        minTarih = minTarih?.ToString("yyyy-MM-dd HH:mm:ss"),
        maxTarih = maxTarih?.ToString("yyyy-MM-dd HH:mm:ss"),
        maxSiraNo
    },
    sistem = new
    {
        os = Environment.OSVersion.VersionString,
        machineName = Environment.MachineName,
        cpuCount = Environment.ProcessorCount,
        is64Bit = Environment.Is64BitOperatingSystem,
        dotnetVersion = Environment.Version.ToString(),
        toplamRamMb = ToplamRamMb(),
    },
    izlenenSurecler = izlenenSurecler.Select(p => new { p.ProcessName, pid = p.Id }).ToArray(),
    kullanim = new
    {
        ortalamaCpuYuzde = Math.Round(ortCpu, 2),
        maxCpuYuzde      = Math.Round(maxCpu, 2),
        ortalamaRamMb    = Math.Round(ortRamMb, 1),
        maxRamMb         = Math.Round(maxRamMb, 1),
    },
    yuk = new
    {
        profil = profilArg,
        s1_rate = s1Rate, s2_rate = s2Rate, s3_rate = s3Rate, s4_peak = s4Peak, s5_rate = s5Rate,
        sure_sn = (int)kosuSure.TotalSeconds
    }
};
File.WriteAllText(Path.Combine(reportDir, "meta.json"),
    JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"\nRaporlar: {Path.GetFullPath(reportDir)}");
Console.WriteLine($"Ozet:     {Path.GetFullPath(summaryPath)}");
Console.WriteLine($"Meta:     {Path.GetFullPath(Path.Combine(reportDir, "meta.json"))}");
Console.WriteLine($"Sistem:   ort CPU %{ortCpu:F1}, max CPU %{maxCpu:F1}, ort RAM {ortRamMb:F0} MB");

static async Task<int[]> ScalarArray(SqlConnection conn, string sql)
{
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = sql;
    cmd.CommandTimeout = 60;
    var list = new List<int>();
    await using var rdr = await cmd.ExecuteReaderAsync();
    while (await rdr.ReadAsync())
    {
        if (!rdr.IsDBNull(0)) list.Add(rdr.GetInt32(0));
    }
    return list.ToArray();
}

static async Task<bool> PortAcikMi(string url)
{
    var uri = new Uri(url);
    try
    {
        using var tcp = new TcpClient();
        var task = tcp.ConnectAsync(uri.Host, uri.Port);
        var done = await Task.WhenAny(task, Task.Delay(2000));
        return done == task && tcp.Connected;
    }
    catch { return false; }
}

static int[] HedefPidleriBul(int[] portlar)
{
    // netstat -ano cikitisini parse ederek LISTENING port -> PID eslesmesini bul
    try
    {
        var psi = new ProcessStartInfo("netstat", "-ano")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(psi)!;
        var ciktisi = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);

        var pidler = new HashSet<int>();
        foreach (var satir in ciktisi.Split('\n'))
        {
            if (!satir.Contains("LISTENING")) continue;
            var parcalar = satir.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parcalar.Length < 5) continue;
            // local addr format: 0.0.0.0:5000  veya  [::]:5000
            var localAddr = parcalar[1];
            var ikinokta  = localAddr.LastIndexOf(':');
            if (ikinokta < 0) continue;
            if (!int.TryParse(localAddr.AsSpan(ikinokta + 1), out var port)) continue;
            if (Array.IndexOf(portlar, port) < 0) continue;
            if (int.TryParse(parcalar[^1], out var pid)) pidler.Add(pid);
        }
        return pidler.ToArray();
    }
    catch { return Array.Empty<int>(); }
}

static async Task OrnekBaslatAsync(List<Process> surecler, StreamWriter sw, CancellationToken ct)
{
    // Process.TotalProcessorTime delta uzerinden CPU yuzdesi hesapla
    var oncekiCpu = surecler.ToDictionary(p => p.Id, p => SafeTotalCpu(p));
    var oncekiZaman = DateTime.Now;
    var inv = CultureInfo.InvariantCulture;

    while (!ct.IsCancellationRequested)
    {
        try { await Task.Delay(2000, ct); }
        catch (OperationCanceledException) { break; }

        var simdi = DateTime.Now;
        var gecenSn = (simdi - oncekiZaman).TotalSeconds;
        oncekiZaman = simdi;
        if (gecenSn <= 0) continue;

        foreach (var p in surecler)
        {
            try
            {
                if (p.HasExited) continue;
                p.Refresh();
                var simdikiCpu = SafeTotalCpu(p);
                var deltaCpu   = (simdikiCpu - oncekiCpu.GetValueOrDefault(p.Id)).TotalSeconds;
                var cpuYuzde   = (deltaCpu / (gecenSn * Environment.ProcessorCount)) * 100.0;
                oncekiCpu[p.Id] = simdikiCpu;
                var ramMb      = p.WorkingSet64 / 1024.0 / 1024.0;
                lock (sw)
                {
                    sw.WriteLine(string.Join(',', new[]
                    {
                        simdi.ToString("HH:mm:ss", inv),
                        p.ProcessName,
                        p.Id.ToString(inv),
                        cpuYuzde.ToString("F2", inv),
                        ramMb.ToString("F1", inv)
                    }));
                }
            }
            catch { /* bir surec olmus olabilir */ }
        }
    }
}

static TimeSpan SafeTotalCpu(Process p)
{
    try { return p.TotalProcessorTime; } catch { return TimeSpan.Zero; }
}

static (double ortCpu, double maxCpu, double ortRamMb, double maxRamMb) ProcessOzetleHesapla(string csvPath)
{
    if (!File.Exists(csvPath)) return (0, 0, 0, 0);
    var lines = File.ReadAllLines(csvPath);
    if (lines.Length < 2) return (0, 0, 0, 0);
    double cpuT = 0, ramT = 0, cpuMax = 0, ramMax = 0; int n = 0;
    var inv = CultureInfo.InvariantCulture;
    for (int i = 1; i < lines.Length; i++)
    {
        var parcalar = lines[i].Split(',');
        if (parcalar.Length < 5) continue;
        if (!double.TryParse(parcalar[3], NumberStyles.Float, inv, out var cpu)) continue;
        if (!double.TryParse(parcalar[4], NumberStyles.Float, inv, out var ram)) continue;
        cpuT += cpu; ramT += ram;
        if (cpu > cpuMax) cpuMax = cpu;
        if (ram > ramMax) ramMax = ram;
        n++;
    }
    return n == 0 ? (0, 0, 0, 0) : (cpuT / n, cpuMax, ramT / n, ramMax);
}

static long ToplamRamMb()
{
    // wmic Win 11 24H2'de kaldirildi; GC.GetGCMemoryInfo runtime icindeki fiziksel RAM degerini verir.
    try
    {
        var bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return bytes / 1024 / 1024;
    }
    catch { return 0; }
}
