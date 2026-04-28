using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using MikroTez.Contracts.Dtos;
using MikroTez.Data;

namespace MikroTez.Monolith.Api.Controllers;

[ApiController]
[Route("api/istatistik")]
public class IstatistikController : ControllerBase
{
    private readonly ApplicationDbContext _db;

    public IstatistikController(ApplicationDbContext db) => _db = db;

    [HttpGet("gunluk")]
    public async Task<ActionResult<IReadOnlyList<GunlukIstatistikDto>>> Gunluk(
        [FromQuery] DateTime? baslangic = null,
        [FromQuery] DateTime? bitis = null)
    {
        baslangic ??= DateTime.Now.AddDays(-30);
        bitis ??= DateTime.Now;

        const string sql = @"
            SELECT CAST(Tarih AS DATE) AS Tarih, COUNT(*) AS Toplam
            FROM GecisKayit
            WHERE Tarih BETWEEN @baslangic AND @bitis
            GROUP BY CAST(Tarih AS DATE)
            ORDER BY Tarih;";

        var rows = new List<GunlukIstatistikDto>();
        var conn = _db.Database.GetDbConnection();
        await _db.Database.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        cmd.Parameters.Add(new SqlParameter("@baslangic", baslangic));
        cmd.Parameters.Add(new SqlParameter("@bitis", bitis));
        await using var rdr = await cmd.ExecuteReaderAsync();
        while (await rdr.ReadAsync())
            rows.Add(new GunlukIstatistikDto(rdr.GetDateTime(0), rdr.GetInt32(1)));
        return Ok(rows);
    }

    [HttpGet("terminal")]
    public async Task<ActionResult<IReadOnlyList<TerminalIstatistikDto>>> Terminal(
        [FromQuery] DateTime? baslangic = null,
        [FromQuery] DateTime? bitis = null)
    {
        baslangic ??= DateTime.Now.AddDays(-30);
        bitis ??= DateTime.Now;

        const string sql = @"
            SELECT TerminalNo, COUNT(*) AS Toplam
            FROM GecisKayit
            WHERE Tarih BETWEEN @baslangic AND @bitis
            GROUP BY TerminalNo
            ORDER BY Toplam DESC;";

        var rows = new List<TerminalIstatistikDto>();
        var conn = _db.Database.GetDbConnection();
        await _db.Database.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        cmd.Parameters.Add(new SqlParameter("@baslangic", baslangic));
        cmd.Parameters.Add(new SqlParameter("@bitis", bitis));
        await using var rdr = await cmd.ExecuteReaderAsync();
        while (await rdr.ReadAsync())
            rows.Add(new TerminalIstatistikDto(
                rdr.IsDBNull(0) ? null : rdr.GetInt32(0),
                rdr.GetInt32(1)));
        return Ok(rows);
    }
}
