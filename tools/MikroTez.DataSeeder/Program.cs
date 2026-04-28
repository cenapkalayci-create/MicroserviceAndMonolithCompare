using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

// DT_TEZ.GecisKayit tablosu dolu oldugu varsayiliyor.
// Bu arac performans icin nonclustered + columnstore indeksleri kurar ve istatistikleri tazeler.

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .Build();

var connStr = config.GetConnectionString("MikroTez")
    ?? throw new InvalidOperationException("ConnectionStrings:MikroTez yok.");

Console.WriteLine("=== MikroTez Indeks Kurucu ===");
Console.WriteLine($"Hedef: {connStr}");

await using (var conn = new SqlConnection(connStr))
{
    await conn.OpenAsync();
    await using var check = conn.CreateCommand();
    check.CommandText = "SELECT COUNT_BIG(*) FROM GecisKayit;";
    check.CommandTimeout = 300;
    var count = (long)(await check.ExecuteScalarAsync() ?? 0L);
    Console.WriteLine($"GecisKayit satir sayisi: {count:N0}");
    if (count == 0)
    {
        Console.WriteLine("Tablo bos. Once veriyi aktarin, sonra bu araci tekrar calistirin.");
        return;
    }
}

var adimlar = new (string ad, string sql)[]
{
    ("PK (SiraNo) - clustered",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.GecisKayit') AND is_primary_key = 1)
       BEGIN
         ALTER TABLE dbo.GecisKayit ALTER COLUMN SiraNo INT NOT NULL;
         ALTER TABLE dbo.GecisKayit ADD CONSTRAINT PK_GecisKayit PRIMARY KEY CLUSTERED (SiraNo);
       END"),

    ("IX PersonelID+Tarih (DESC)",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_GecisKayit_Personel_Tarih' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED INDEX IX_GecisKayit_Personel_Tarih
         ON dbo.GecisKayit (PersonelID, Tarih DESC)
         INCLUDE (TerminalNo, GecisTip, CardID, TcNo);"),

    ("IX TerminalNo+Tarih (DESC)",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_GecisKayit_Terminal_Tarih' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED INDEX IX_GecisKayit_Terminal_Tarih
         ON dbo.GecisKayit (TerminalNo, Tarih DESC)
         INCLUDE (PersonelID, GecisTip);"),

    ("IX Tarih (DESC)",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_GecisKayit_Tarih' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED INDEX IX_GecisKayit_Tarih
         ON dbo.GecisKayit (Tarih DESC);"),

    ("IX TcNo",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_GecisKayit_TcNo' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED INDEX IX_GecisKayit_TcNo ON dbo.GecisKayit (TcNo);"),

    ("IX CardID",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_GecisKayit_CardID' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED INDEX IX_GecisKayit_CardID ON dbo.GecisKayit (CardID);"),

    ("Columnstore (analitik)",
     @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='CCI_GecisKayit_Analitik' AND object_id=OBJECT_ID('dbo.GecisKayit'))
       CREATE NONCLUSTERED COLUMNSTORE INDEX CCI_GecisKayit_Analitik
         ON dbo.GecisKayit (PersonelID, TerminalNo, Tarih, GecisTip);"),

    ("UPDATE STATISTICS",
     "UPDATE STATISTICS dbo.GecisKayit WITH FULLSCAN;"),
};

var toplam = Stopwatch.StartNew();
await using (var conn = new SqlConnection(connStr))
{
    await conn.OpenAsync();
    foreach (var (ad, sql) in adimlar)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = 1800;
            await cmd.ExecuteNonQueryAsync();
            sw.Stop();
            Console.WriteLine($"  [OK ] {ad,-30} ({sw.Elapsed:mm\\:ss})");
        }
        catch (Exception ex)
        {
            sw.Stop();
            Console.WriteLine($"  [HATA] {ad,-30} -> {ex.Message}");
        }
    }
}

toplam.Stop();
Console.WriteLine($"\nBitti. Toplam sure: {toplam.Elapsed:mm\\:ss}");
