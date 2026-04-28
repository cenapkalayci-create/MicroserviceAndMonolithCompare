using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using MikroTez.Contracts.Dtos;

namespace MikroTez.AggregationService.Controllers;

[ApiController]
[Route("api/istatistik")]
public class IstatistikController : ControllerBase
{
    private readonly string _connStr;

    public IstatistikController(IConfiguration config)
    {
        _connStr = config.GetConnectionString("MikroTez")
            ?? throw new InvalidOperationException("ConnectionStrings:MikroTez yok.");
    }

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

        await using var conn = new SqlConnection(_connStr);
        var rows = (await conn.QueryAsync<GunlukIstatistikDto>(
            new CommandDefinition(sql, new { baslangic, bitis }, commandTimeout: 120))).AsList();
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

        await using var conn = new SqlConnection(_connStr);
        var rows = (await conn.QueryAsync<TerminalIstatistikDto>(
            new CommandDefinition(sql, new { baslangic, bitis }, commandTimeout: 120))).AsList();
        return Ok(rows);
    }
}
