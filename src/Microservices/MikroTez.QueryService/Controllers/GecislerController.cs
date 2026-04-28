using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using MikroTez.Contracts.Dtos;

namespace MikroTez.QueryService.Controllers;

[ApiController]
[Route("api/gecisler")]
public class GecislerController : ControllerBase
{
    private const string BaseSelect = @"
        SELECT SiraNo, PersonelID, TerminalNo, Tarih, GecisTip, KayitTar, Saat, CardID, TcNo
        FROM GecisKayit";

    private readonly string _connStr;
    private readonly IHttpClientFactory _httpFactory;

    public GecislerController(IConfiguration config, IHttpClientFactory httpFactory)
    {
        _connStr = config.GetConnectionString("MikroTez")
            ?? throw new InvalidOperationException("ConnectionStrings:MikroTez yok.");
        _httpFactory = httpFactory;
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<GecisKayitDto>> Get(int id)
    {
        var sql = BaseSelect + " WHERE SiraNo = @id;";
        await using var conn = new SqlConnection(_connStr);
        var row = await conn.QueryFirstOrDefaultAsync<GecisKayitDto>(sql, new { id });
        return row is null ? NotFound() : Ok(row);
    }

    [HttpGet("personel/{personelId:int}")]
    public async Task<ActionResult<SayfaliSonucDto<GecisKayitDto>>> PersonelGecisleri(
        int personelId,
        [FromQuery] DateTime? baslangic = null,
        [FromQuery] DateTime? bitis = null,
        [FromQuery] int sayfa = 1,
        [FromQuery] int boyut = 50)
    {
        baslangic ??= new DateTime(2000, 1, 1);
        bitis ??= DateTime.Now;
        boyut = Math.Clamp(boyut, 1, 500);

        const string sayimSql = @"
            SELECT COUNT_BIG(*) FROM GecisKayit
            WHERE PersonelID = @personelId AND Tarih BETWEEN @baslangic AND @bitis;";

        var veriSql = BaseSelect + @"
            WHERE PersonelID = @personelId AND Tarih BETWEEN @baslangic AND @bitis
            ORDER BY Tarih DESC
            OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;";

        await using var conn = new SqlConnection(_connStr);
        var parms = new { personelId, baslangic, bitis, skip = (sayfa - 1) * boyut, take = boyut };
        var toplam = await conn.ExecuteScalarAsync<long>(sayimSql, parms);
        var veriler = (await conn.QueryAsync<GecisKayitDto>(veriSql, parms)).AsList();
        return Ok(new SayfaliSonucDto<GecisKayitDto>(veriler, sayfa, boyut, toplam));
    }

    [HttpGet("terminal/{terminalNo:int}")]
    public async Task<ActionResult<SayfaliSonucDto<GecisKayitDto>>> TerminalGecisleri(
        int terminalNo,
        [FromQuery] DateTime? baslangic = null,
        [FromQuery] DateTime? bitis = null,
        [FromQuery] int sayfa = 1,
        [FromQuery] int boyut = 50)
    {
        baslangic ??= new DateTime(2000, 1, 1);
        bitis ??= DateTime.Now;
        boyut = Math.Clamp(boyut, 1, 500);

        const string sayimSql = @"
            SELECT COUNT_BIG(*) FROM GecisKayit
            WHERE TerminalNo = @terminalNo AND Tarih BETWEEN @baslangic AND @bitis;";

        var veriSql = BaseSelect + @"
            WHERE TerminalNo = @terminalNo AND Tarih BETWEEN @baslangic AND @bitis
            ORDER BY Tarih DESC
            OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;";

        await using var conn = new SqlConnection(_connStr);
        var parms = new { terminalNo, baslangic, bitis, skip = (sayfa - 1) * boyut, take = boyut };
        var toplam = await conn.ExecuteScalarAsync<long>(sayimSql, parms);
        var veriler = (await conn.QueryAsync<GecisKayitDto>(veriSql, parms)).AsList();
        return Ok(new SayfaliSonucDto<GecisKayitDto>(veriler, sayfa, boyut, toplam));
    }

    [HttpGet("ara")]
    public async Task<ActionResult<SayfaliSonucDto<GecisKayitDto>>> Ara(
        [FromQuery] string? tcNo = null,
        [FromQuery] string? cardId = null,
        [FromQuery] DateTime? baslangic = null,
        [FromQuery] DateTime? bitis = null,
        [FromQuery] int sayfa = 1,
        [FromQuery] int boyut = 50)
    {
        baslangic ??= new DateTime(2000, 1, 1);
        bitis ??= DateTime.Now;
        boyut = Math.Clamp(boyut, 1, 200);

        var where = "Tarih BETWEEN @baslangic AND @bitis";
        var parms = new DynamicParameters();
        parms.Add("baslangic", baslangic);
        parms.Add("bitis", bitis);
        parms.Add("skip", (sayfa - 1) * boyut);
        parms.Add("take", boyut);

        if (!string.IsNullOrWhiteSpace(tcNo))
        {
            where += " AND TcNo LIKE @tcNo";
            parms.Add("tcNo", $"%{tcNo}%");
        }
        if (!string.IsNullOrWhiteSpace(cardId))
        {
            where += " AND CardID LIKE @cardId";
            parms.Add("cardId", $"%{cardId}%");
        }

        var sayimSql = $"SELECT COUNT_BIG(*) FROM GecisKayit WHERE {where};";
        var veriSql = BaseSelect + $@"
            WHERE {where}
            ORDER BY Tarih DESC
            OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;";

        await using var conn = new SqlConnection(_connStr);
        var toplam = await conn.ExecuteScalarAsync<long>(sayimSql, parms);
        var veriler = (await conn.QueryAsync<GecisKayitDto>(veriSql, parms)).AsList();
        return Ok(new SayfaliSonucDto<GecisKayitDto>(veriler, sayfa, boyut, toplam));
    }

    [HttpGet("son-gecis/{personelId:int}")]
    public async Task<ActionResult<GecisKayitDto>> SonGecis(int personelId)
    {
        var cacheKey = $"son-gecis:{personelId}";
        var http = _httpFactory.CreateClient("cache");

        try
        {
            using var resp = await http.GetAsync($"/cache/{Uri.EscapeDataString(cacheKey)}");
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                if (!string.IsNullOrEmpty(body))
                {
                    var cached = JsonSerializer.Deserialize<GecisKayitDto>(body,
                        new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    if (cached is not null) return Ok(cached);
                }
            }
        }
        catch { /* cache kapaliysa sessiz dus */ }

        var sql = BaseSelect + @"
            WHERE PersonelID = @personelId
            ORDER BY Tarih DESC
            OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY;";

        await using var conn = new SqlConnection(_connStr);
        var row = await conn.QueryFirstOrDefaultAsync<GecisKayitDto>(sql, new { personelId });
        if (row is null) return NotFound();

        try
        {
            var payload = JsonSerializer.Serialize(row, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
            await http.PostAsync($"/cache/{Uri.EscapeDataString(cacheKey)}?ttlSeconds=30", content);
        }
        catch { /* cache kapaliysa sessiz dus */ }

        return Ok(row);
    }
}
