using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MikroTez.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddMemoryCache();

var connStr = builder.Configuration.GetConnectionString("MikroTez")
    ?? throw new InvalidOperationException("ConnectionStrings:MikroTez yok.");

builder.Services.AddDbContext<ApplicationDbContext>(o =>
    o.UseSqlServer(connStr, sql => sql.CommandTimeout(120))
     .EnableServiceProviderCaching());

var app = builder.Build();

// Startup'ta indeks kontrolu — eksikse uyari ver (timeout'larin %95 sebebi).
await IndexKontrol(connStr, app.Logger);

app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();

app.MapGet("/", () => Results.Redirect("/swagger"));

app.Run();

static async Task IndexKontrol(string connStr, ILogger logger)
{
    try
    {
        await using var conn = new SqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT
              MAX(CASE WHEN name = 'IX_GecisKayit_Personel_Tarih' THEN 1 ELSE 0 END) AS HasPersonel,
              MAX(CASE WHEN name = 'IX_GecisKayit_Terminal_Tarih' THEN 1 ELSE 0 END) AS HasTerminal,
              MAX(CASE WHEN name = 'IX_GecisKayit_Tarih'          THEN 1 ELSE 0 END) AS HasTarih,
              MAX(CASE WHEN type = 6                              THEN 1 ELSE 0 END) AS HasColumnstore
            FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.GecisKayit');";
        cmd.CommandTimeout = 10;
        await using var rdr = await cmd.ExecuteReaderAsync();
        if (await rdr.ReadAsync())
        {
            var hp = rdr.GetInt32(0); var ht = rdr.GetInt32(1);
            var hd = rdr.GetInt32(2); var hc = rdr.GetInt32(3);
            if (hp == 0 || ht == 0 || hd == 0 || hc == 0)
            {
                logger.LogWarning(
                    "GecisKayit indekslerin bir veya birkaci eksik (Personel={hp}, Terminal={ht}, Tarih={hd}, Columnstore={hc}). " +
                    "Yuk altinda timeout alma ihtimali yuksek. Cozum: ./scripts/seed-data.ps1",
                    hp, ht, hd, hc);
            }
            else
            {
                logger.LogInformation("GecisKayit indeksleri tam — yuk testi icin hazir.");
            }
        }
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Indeks kontrolu basarisiz (DB'ye ulasilamiyor olabilir).");
    }
}
