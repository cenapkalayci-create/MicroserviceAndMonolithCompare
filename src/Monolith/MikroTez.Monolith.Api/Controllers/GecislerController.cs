using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MikroTez.Contracts.Dtos;
using MikroTez.Data;

namespace MikroTez.Monolith.Api.Controllers;

[ApiController]
[Route("api/gecisler")]
public class GecislerController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;

    public GecislerController(ApplicationDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    private static GecisKayitDto Map(Data.Entities.GecisKayit g) =>
        new(g.SiraNo, g.PersonelID, g.TerminalNo, g.Tarih, g.GecisTip, g.KayitTar, g.Saat, g.CardID, g.TcNo);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<GecisKayitDto>> Get(int id)
    {
        var g = await _db.GecisKayitlari.AsNoTracking()
            .FirstOrDefaultAsync(x => x.SiraNo == id);
        return g is null ? NotFound() : Ok(Map(g));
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

        var q = _db.GecisKayitlari.AsNoTracking()
            .Where(x => x.PersonelID == personelId && x.Tarih >= baslangic && x.Tarih <= bitis);

        var toplam = await q.LongCountAsync();
        var list = await q
            .OrderByDescending(x => x.Tarih)
            .Skip((sayfa - 1) * boyut)
            .Take(boyut)
            .ToListAsync();

        return Ok(new SayfaliSonucDto<GecisKayitDto>(list.Select(Map).ToList(), sayfa, boyut, toplam));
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

        var q = _db.GecisKayitlari.AsNoTracking()
            .Where(x => x.TerminalNo == terminalNo && x.Tarih >= baslangic && x.Tarih <= bitis);

        var toplam = await q.LongCountAsync();
        var list = await q
            .OrderByDescending(x => x.Tarih)
            .Skip((sayfa - 1) * boyut)
            .Take(boyut)
            .ToListAsync();

        return Ok(new SayfaliSonucDto<GecisKayitDto>(list.Select(Map).ToList(), sayfa, boyut, toplam));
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

        var q = _db.GecisKayitlari.AsNoTracking()
            .Where(x => x.Tarih >= baslangic && x.Tarih <= bitis);

        if (!string.IsNullOrWhiteSpace(tcNo))
            q = q.Where(x => x.TcNo != null && EF.Functions.Like(x.TcNo, $"%{tcNo}%"));
        if (!string.IsNullOrWhiteSpace(cardId))
            q = q.Where(x => x.CardID != null && EF.Functions.Like(x.CardID, $"%{cardId}%"));

        var toplam = await q.LongCountAsync();
        var list = await q
            .OrderByDescending(x => x.Tarih)
            .Skip((sayfa - 1) * boyut)
            .Take(boyut)
            .ToListAsync();

        return Ok(new SayfaliSonucDto<GecisKayitDto>(list.Select(Map).ToList(), sayfa, boyut, toplam));
    }

    [HttpGet("son-gecis/{personelId:int}")]
    public async Task<ActionResult<GecisKayitDto>> SonGecis(int personelId)
    {
        var cacheKey = $"son-gecis:{personelId}";
        if (_cache.TryGetValue<GecisKayitDto>(cacheKey, out var cached) && cached is not null)
            return Ok(cached);

        var g = await _db.GecisKayitlari.AsNoTracking()
            .Where(x => x.PersonelID == personelId)
            .OrderByDescending(x => x.Tarih)
            .FirstOrDefaultAsync();

        if (g is null) return NotFound();
        var dto = Map(g);
        _cache.Set(cacheKey, dto, TimeSpan.FromSeconds(30));
        return Ok(dto);
    }
}
