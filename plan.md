# MikroTez — Personel Kapı Geçişleri: Monolit vs Mikroservis Karşılaştırma Projesi

## GÜNCELLEME (şema gerçek veriye uyarlandı)

Kullanıcı mevcut veritabanını (`localhost\SQLEXPRESS` / `DT_TEZ`) ve hazır tablo **`GecisKayit`**'ı kullanıyor. Aşağıdaki plan metninde yer alan örnek şema (`KapiGecisleri`, `Personeller`, `Kapilar`) **ARTIK GEÇERLİ DEĞİL** — proje kodu gerçek kolonlara göre refactor edildi:

- **Tablo:** `dbo.GecisKayit` (tek tablo, Personel/Kapı lookup tablosu YOK) — 5.372.185 satır
- **Kolonlar:** `SiraNo int PK` · `PersonelID int NULL` · `TerminalNo int NULL` · `Tarih datetime NULL` · `GecisTip varchar(50) NULL` · `KayitTar datetime NULL` · `Saat varchar(10) NULL` · `CardID varchar(50) NULL` · `TcNo varchar(50) NULL`
- Endpoint'lerde `/kapi/{kapiId}` → **`/terminal/{terminalNo}`**; `ara` endpoint'i isim/departman yerine **`tcNo` / `cardId`** ile arama yapar.
- İstatistik endpoint'leri yalnızca **Toplam** döner (Giriş/Çıkış ayrımı yok — veri bu ayrıma uygun değil, benchmark için de gereksiz).
- DataSeeder artık veri üretmez — **hazır veriye indeks + columnstore + UPDATE STATISTICS** kurar (`tools/MikroTez.DataSeeder`).

Aşağıdaki orijinal plan **genel mimari ve benchmark stratejisi** için hâlâ referans kabul edilebilir; sadece tablo/kolon örnekleri eskidir.

---

## Context

Kullanıcı (ertansa3@gmail.com), 5.372.185 kayıtlık "personel kapı geçişleri" tablosunu hem **klasik monolitik Web API** hem de **mikroservis mimarisi** ile sorgulayıp iki yaklaşımın **performans farkını ölçmek** istiyor. Amaç: sunum/ödev/demo için somut sayılarla (P50/P95/P99 latency, RPS, throughput) iki mimariyi karşılaştırmak.

**Kullanıcının tercihleri (AskUserQuestion ile netleşti):**
- Veritabanı: **SQL Server 2022** (Developer Edition ücretsiz)
- Protokol: **REST (HTTP/JSON)** — mikroservis overhead'ini en net gösteren yaklaşım
- Mikroservis bölümleme: **Fonksiyona göre** (Gateway + QueryService + AggregationService + CacheService)
- Ortam: **Lokal** (Docker değil, `dotnet run` / Visual Studio ile çalışacak)
- Dil/Framework: **C# + .NET 10** (sistemde kurulu SDK: 10.0.103; EF Core 9/10 kullanılacak)

Proje tek `MikroTez.sln` altında toplanacak, iki mimari de aynı veritabanına bağlanacak (adil karşılaştırma için), aynı endpoint sözleşmelerine sahip olacak, ve NBomber ile load test edilecek.

---

## Yüksek Seviye Mimari

```
                    ┌───────────────────────────────────────┐
                    │       SQL Server 2022 (localhost)     │
                    │   MikroTez DB — ~5.3M KapiGecisi      │
                    └───────────────────────────────────────┘
                       ▲                        ▲
                       │                        │
           ┌───────────┴────────┐     ┌─────────┴───────────┐
           │ Monolith API :5000 │     │ Microservices Stack │
           │ (tek süreç, EF)    │     └─────────────────────┘
           └────────────────────┘            ▲
                       ▲                     │
                       │            ┌────────┴─────────┐
                       │            │ Gateway :5100    │ (YARP)
                       │            └──────────────────┘
                       │               │    │     │
                       │       ┌───────┘    │     └────────┐
                       │       ▼            ▼              ▼
                       │  Query :5101  Aggreg :5102  Cache :5103
                       │
                       └──── NBomber Load Tests (aynı senaryolar)
```

**Kritik ilke:** İki mimari de **aynı veritabanı, aynı endpoint sözleşmesi, aynı iş mantığı** kullanacak. Tek fark: kod yapısı (tek proses vs çok proses + HTTP hop). Böylece sonuçlar yorumlanabilir olur.

---

## Proje / Çözüm Yapısı

```
C:\Users\ersin\Desktop\MikroTez\
├── MikroTez.sln
├── plan.md                                  # Bu plan
├── README.md                                # Kurulum + benchmark sonuçları
├── src\
│   ├── Shared\
│   │   ├── MikroTez.Contracts\              # DTO'lar, request/response modelleri
│   │   └── MikroTez.Data\                   # EF DbContext + entities + migrations
│   ├── Monolith\
│   │   └── MikroTez.Monolith.Api\           # Port 5000 — tek süreçli API
│   └── Microservices\
│       ├── MikroTez.Gateway\                # Port 5100 — YARP reverse proxy
│       ├── MikroTez.QueryService\           # Port 5101 — nokta/aralık sorgular
│       ├── MikroTez.AggregationService\     # Port 5102 — GROUP BY / istatistik
│       └── MikroTez.CacheService\           # Port 5103 — in-memory cache wrapper
├── tools\
│   └── MikroTez.DataSeeder\                 # Console app — 5.3M kayıt üretir
├── tests\
│   └── MikroTez.LoadTests\                  # NBomber senaryoları + raporlar
└── scripts\
    ├── seed-data.ps1                        # Veritabanını sıfırla + seed et
    ├── run-monolith.ps1                     # Monolit API'yi başlat
    ├── run-microservices.ps1                # 4 mikroservisi paralel başlat
    └── run-benchmark.ps1                    # NBomber'ı çalıştır + rapor aç
```

---

## Veri Modeli

### SQL Server Tabloları

```csharp
// MikroTez.Data/Entities/KapiGecisi.cs
public class KapiGecisi
{
    public long Id { get; set; }             // BIGINT IDENTITY
    public int PersonelId { get; set; }      // FK
    public int KapiId { get; set; }          // FK
    public DateTime GecisZamani { get; set; }
    public byte GecisTipi { get; set; }      // 0: giriş, 1: çıkış
    public string? KartNo { get; set; }      // NVARCHAR(20)
}

public class Personel
{
    public int Id { get; set; }
    public string Ad { get; set; } = "";
    public string Soyad { get; set; } = "";
    public string Departman { get; set; } = "";
    public bool Aktif { get; set; }
}

public class Kapi
{
    public int Id { get; set; }
    public string Ad { get; set; } = "";     // "Ana Giriş", "Kafeterya" vb.
    public string Lokasyon { get; set; } = "";
}
```

### İndeksler (performans için kritik)

```sql
-- Clustered index: Id üzerinde (default PK)
-- Nonclustered index'ler:
CREATE NONCLUSTERED INDEX IX_KapiGecisi_Personel_Zaman
    ON KapiGecisleri (PersonelId, GecisZamani DESC)
    INCLUDE (KapiId, GecisTipi);

CREATE NONCLUSTERED INDEX IX_KapiGecisi_Kapi_Zaman
    ON KapiGecisleri (KapiId, GecisZamani DESC)
    INCLUDE (PersonelId, GecisTipi);

CREATE NONCLUSTERED INDEX IX_KapiGecisi_Zaman
    ON KapiGecisleri (GecisZamani DESC);

-- Aggregation senaryoları için columnstore (opsiyonel ama demo'da fark yaratır)
CREATE NONCLUSTERED COLUMNSTORE INDEX CCI_KapiGecisi_Analitik
    ON KapiGecisleri (PersonelId, KapiId, GecisZamani, GecisTipi);
```

---

## Endpoint Sözleşmesi (her iki mimaride aynı)

| # | Method | Path | Açıklama | Senaryo Tipi |
|---|--------|------|----------|--------------|
| 1 | GET | `/api/gecisler/{id}` | Tek kayıt | Point lookup |
| 2 | GET | `/api/gecisler/personel/{personelId}?baslangic&bitis&sayfa&boyut` | Personelin geçiş geçmişi | Range query (indexed) |
| 3 | GET | `/api/gecisler/kapi/{kapiId}?baslangic&bitis&sayfa&boyut` | Kapının geçiş listesi | Range query (indexed) |
| 4 | GET | `/api/istatistik/gunluk?baslangic&bitis` | Tarih bazlı günlük toplam | Aggregation |
| 5 | GET | `/api/istatistik/kapi?baslangic&bitis` | Kapı bazlı toplam/yoğunluk | Aggregation + GROUP BY |
| 6 | GET | `/api/gecisler/ara?personelAdi&departman&baslangic&bitis` | Join'li arama | Complex (join) |
| 7 | GET | `/api/gecisler/son-gecis/{personelId}` | Personelin son geçişi | Point lookup (cache candidate) |

**Routing (Microservices tarafı — Gateway/YARP):**
- `1, 2, 3, 6, 7` → **QueryService** (5101)
- `4, 5` → **AggregationService** (5102)
- Cache dekoratörü: endpoint #7 Gateway veya QueryService'te `CacheService`'e (5103) HTTP ile sorar, cache miss'te DB'ye gider. Bu, demo'da cache servisinin ağırlığını gösterir.

---

## Data Seeder Stratejisi (~5.372.185 kayıt)

`MikroTez.DataSeeder` console app şu sırayla çalışır:

1. **Veritabanını sıfırla:** `DROP DATABASE IF EXISTS MikroTez; CREATE DATABASE MikroTez;`
2. **Migrations uygula:** `dotnet ef database update`
3. **Lookup tabloları:** 500 personel, 30 kapı üret (Bogus ile — `MikroTez.DataSeeder/DataGenerator.cs`).
4. **Ana tablo (5.372.185 satır):** `SqlBulkCopy` ile batch batch yaz.
   - Batch boyutu: **50.000 satır**
   - Toplam batch sayısı: ~108
   - Her batch: `DataTable` hazırla → `SqlBulkCopy.WriteToServer()`
   - Minimal logging: `ALTER DATABASE MikroTez SET RECOVERY SIMPLE;` (bulk insert'i hızlandırır)
   - **Tahmini süre:** 2-4 dakika (SSD'de, local SQL Server'da)
5. **İndeksleri oluştur:** Seed sonrası (önce insert, sonra index — 10x hızlı).
6. **`UPDATE STATISTICS`** çalıştır — SQL Server'ın query planner'ı için.

**Veri dağılımı (gerçekçi):**
- Tarih aralığı: Son 2 yıl (2024-04-24 → 2026-04-24)
- Personel başına ortalama geçiş: ~10.744 (5.3M / 500)
- Zamansal dağılım: iş saatlerinde (08:00-18:00) yoğun, hafta sonu seyrek
- `GecisTipi`: Her personel için giriş-çıkış sırası mantıklı

Bogus kullanımı için referans: `Bogus.Faker<KapiGecisi>` — `MikroTez.DataSeeder/DataGenerator.cs` içinde tek helper.

---

## Monolith API (MikroTez.Monolith.Api)

**Tek süreç, tüm endpoint'ler burada.**

- `Program.cs`: Minimal API veya Controller-based. Öneri: **Controller-based** — microservices ile simetri için.
- DB erişimi: **EF Core** (AsNoTracking, `.AsSplitQuery()` join'li sorgularda).
- Cache: `IMemoryCache` (in-proc) — endpoint #7 için.
- Logging: Serilog (console + seq opsiyonel).
- Swagger aktif.

**Kritik: Aggregation sorguları raw SQL / `FromSqlRaw` ile yazılacak** — EF'in generated SQL'i büyük tabloda yavaş kalır. Örnek:

```csharp
// MikroTez.Monolith.Api/Controllers/IstatistikController.cs
var sql = @"
    SELECT CAST(GecisZamani AS DATE) AS Tarih, COUNT(*) AS Toplam
    FROM KapiGecisleri
    WHERE GecisZamani BETWEEN @baslangic AND @bitis
    GROUP BY CAST(GecisZamani AS DATE)
    ORDER BY Tarih";
```

**Port:** 5000 (HTTPS 5001).

---

## Microservices Stack

### 1. Gateway — MikroTez.Gateway (port 5100)

- **YARP** (Yarp.ReverseProxy 2.x) — `appsettings.json`'da route config.
- Sorumluluk: sadece routing ve load-balancing demo'su (tek instance ama config ile scale-ready).
- **Cross-cutting:** request logging, timeout (10s), retry policy.

```json
// appsettings.json — route örneği
"ReverseProxy": {
  "Routes": {
    "query": { "ClusterId": "query", "Match": { "Path": "/api/gecisler/{**catch-all}" } },
    "stats": { "ClusterId": "aggregation", "Match": { "Path": "/api/istatistik/{**catch-all}" } }
  },
  "Clusters": {
    "query":       { "Destinations": { "d1": { "Address": "http://localhost:5101/" } } },
    "aggregation": { "Destinations": { "d1": { "Address": "http://localhost:5102/" } } }
  }
}
```

### 2. QueryService (port 5101)

- Endpoint'ler 1, 2, 3, 6, 7.
- **Dapper** kullan (EF yerine) — micro-optimize, mikroservisin daha hafif olduğunu gösterir.
- `SqlConnection` pool'u default. `CommandTimeout = 30`.
- Cache lookup: endpoint #7'de CacheService'e HTTP çağrısı yapar (gerçek bir microservice hop'u oluşturur, demo değeri yüksek).

### 3. AggregationService (port 5102)

- Endpoint'ler 4, 5.
- Raw SQL + Dapper.
- Aggregation sorguları için columnstore index kullanılacak şekilde yazılır (SQL Server otomatik seçer).

### 4. CacheService (port 5103)

- **In-memory cache** (`IMemoryCache`) ile sarılmış basit KV store.
- Endpoint: `GET /cache/{key}`, `POST /cache/{key}` (body: value, query: ttlSeconds).
- **Neden ayrı servis:** microservice overhead'ini (ekstra HTTP hop) ölçmek için kritik. Monolit bu hop'u yapmıyor → demo'da fark net görünecek.

---

## Paketler (NuGet)

**Shared:**
- `Microsoft.EntityFrameworkCore.SqlServer`
- `Microsoft.EntityFrameworkCore.Design`
- `Dapper`
- `Microsoft.Data.SqlClient`

**Seeder:**
- `Bogus`
- `Spectre.Console` (progress bar — opsiyonel ama şık)

**Gateway:**
- `Yarp.ReverseProxy`

**Logging:**
- `Serilog.AspNetCore`
- `Serilog.Sinks.Console`

**Load Test:**
- `NBomber`
- `NBomber.Http`

---

## Benchmark Stratejisi — MikroTez.LoadTests

NBomber senaryoları (her biri hem Monolit hem Microservices'e karşı çalıştırılacak):

| # | Senaryo | Yük | Süre | Ölçülen |
|---|---------|-----|------|---------|
| S1 | **Point Lookup** — rastgele ID'ye GET | 200 RPS | 60 sn | P50/P95/P99, RPS |
| S2 | **Range Query** — rastgele personel + 30 gün | 100 RPS | 60 sn | P50/P95/P99 |
| S3 | **Aggregation** — rastgele 90 günlük günlük toplam | 30 RPS | 60 sn | P50/P95/P99 |
| S4 | **Mixed** — %60 S1, %30 S2, %10 S3 | ramp 50→300 | 90 sn | Throughput, error rate |
| S5 | **Cache Stress** — son-gecis endpoint'ine aynı 50 personel | 500 RPS | 60 sn | Cache hit etkisi |

**Çıktı:** NBomber HTML raporları (`tests/MikroTez.LoadTests/reports/`). Her senaryo için iki rapor (monolit + microservices), README'de tablolaştırılacak.

**Karşılaştırma metrikleri:**
- Latency median farkı (ms)
- P95/P99 kuyruk latency farkı
- Max RPS (throughput tavanı)
- Error rate
- CPU/RAM kullanımı (Process Explorer ile manuel veya `dotnet-counters`)

---

## Beklenen Sonuçlar (Hipotez — demo'da tartışılacak)

| Senaryo | Monolit Beklenti | Microservices Beklenti | Neden |
|---------|------------------|------------------------|-------|
| S1 Point | ~2-5 ms P50 | ~5-10 ms P50 | Gateway + network hop |
| S2 Range | ~15-30 ms | ~20-40 ms | Aynı DB, farkı hop kadar |
| S3 Agg | ~100-300 ms | ~105-310 ms | Ağırlıkla DB-bound, hop görünmez |
| S4 Mixed | Yüksek throughput | Biraz düşük (single-instance) | Microservices tek instance'da dezavantajlı |
| S5 Cache | Çok hızlı (~1 ms) | Yavaş (~5-8 ms) | In-proc vs HTTP-cache hop |

**Önemli anlatı:** Microservices single-instance'da **yavaş** görünür (ek HTTP hop nedeniyle). Avantajı sadece **her servisi ayrı scale edebilmek** ve **sorumluluk ayrımı**. Ödev sunumunda bu trade-off mutlaka vurgulanacak — aksi takdirde "microservices hep daha yavaşmış" yanlış mesajı çıkar.

---

## Uygulama Sırası (Implementation Phases)

1. **Solution + proje iskeleti** (`dotnet new sln`, `dotnet new webapi` vs.)
2. **MikroTez.Data**: Entity'ler, DbContext, initial migration
3. **MikroTez.DataSeeder**: Bogus + SqlBulkCopy ile 5.3M seed
4. **Seed çalıştır + indeksleri oluştur** (tek komut: `scripts/seed-data.ps1`)
5. **MikroTez.Monolith.Api**: Tüm endpoint'ler (7 adet) + Swagger
6. **Manuel duman testi**: Swagger'dan her endpoint'i tıkla, dönüyor mu?
7. **MikroTez.Contracts**: DTO'ları ayıklayıp paylaşılan projeye taşı
8. **MikroTez.QueryService**: 1,2,3,6,7 endpoint'lerini Dapper ile yaz
9. **MikroTez.AggregationService**: 4,5 endpoint'lerini Dapper ile yaz
10. **MikroTez.CacheService**: In-memory KV endpoint'leri
11. **MikroTez.Gateway**: YARP config + route'lar
12. **run-microservices.ps1**: 4 servisi paralel başlatan script
13. **Manuel duman testi**: Gateway (`http://localhost:5100`) üzerinden aynı endpoint'leri dene
14. **MikroTez.LoadTests**: NBomber senaryoları (5 senaryo)
15. **Benchmark çalıştır**: Monolit için → sonuç kaydet → Microservices için → sonuç kaydet
16. **README.md**: Sonuç tablosu, grafikler, yorum

---

## Kritik Dosyalar (implementation'da değişecek)

| Dosya | Sorumluluk |
|-------|-----------|
| `src/Shared/MikroTez.Data/ApplicationDbContext.cs` | EF DbContext, 3 DbSet |
| `src/Shared/MikroTez.Data/Entities/KapiGecisi.cs` | Ana entity |
| `src/Shared/MikroTez.Contracts/Dtos/*.cs` | API DTO'ları |
| `tools/MikroTez.DataSeeder/Program.cs` | Seed orchestration |
| `tools/MikroTez.DataSeeder/DataGenerator.cs` | Bogus ile fake data |
| `src/Monolith/MikroTez.Monolith.Api/Controllers/GecislerController.cs` | 1,2,3,6,7 |
| `src/Monolith/MikroTez.Monolith.Api/Controllers/IstatistikController.cs` | 4,5 |
| `src/Microservices/MikroTez.Gateway/appsettings.json` | YARP routes |
| `src/Microservices/MikroTez.QueryService/Program.cs` | Dapper + endpoints |
| `src/Microservices/MikroTez.AggregationService/Program.cs` | Dapper + aggregations |
| `src/Microservices/MikroTez.CacheService/Program.cs` | IMemoryCache endpoints |
| `tests/MikroTez.LoadTests/Program.cs` | NBomber scenarios |
| `scripts/*.ps1` | Çalıştırma yardımcıları |
| `README.md` | Kurulum + sonuç tablosu |

---

## Verification (nasıl doğrulayacağız)

1. **Seed doğrulaması:**
   ```sql
   SELECT COUNT(*) FROM KapiGecisleri;  -- beklenen: 5372185
   SELECT COUNT(DISTINCT PersonelId) FROM KapiGecisleri;  -- beklenen: ~500
   SELECT MIN(GecisZamani), MAX(GecisZamani) FROM KapiGecisleri;  -- son 2 yıl aralığı
   ```
2. **Monolit duman testi:** `scripts/run-monolith.ps1` → `https://localhost:5001/swagger` → her endpoint'i tek tek dene, 200 OK dönmeli.
3. **Microservices duman testi:** `scripts/run-microservices.ps1` → `http://localhost:5100/api/gecisler/123` → aynı yanıt gelmeli.
4. **Karşılaştırma testi:** Aynı query'yi iki mimariye at, yanıtlar eşit olmalı (veri farkı olmamalı).
5. **Benchmark:** `scripts/run-benchmark.ps1` → NBomber raporları oluşur → `tests/MikroTez.LoadTests/reports/` altında HTML + CSV. Sunum için tablolaştırılır.

---

## Açık Kalan / Sunumda Değinilecek Noktalar

- **Tek DB kullanılıyor:** "Gerçek microservices'te her servisin kendi DB'si olur" — bu demo'da kasten basitleştirildi; amaç mimari iletişim overhead'ini ölçmek, veri bölümlemesini değil.
- **Tek instance:** Microservices gerçek gücünü horizontal scaling'te gösterir. Bu demo single-instance olduğu için dezavantajlı görünebilir — bu bir "feature" değil, demo sınırı. Sunumda açıkça belirtilecek.
- **REST seçildi (gRPC değil):** HTTP/JSON overhead'ini daha net gösteriyor. gRPC seçilseydi fark daha küçük olurdu.
- **Cache mimarisi:** Monolit `IMemoryCache` (in-proc), microservice ayrı HTTP servis — bu fark bilinçli, cache mimarisinin maliyetini göstermek için.
