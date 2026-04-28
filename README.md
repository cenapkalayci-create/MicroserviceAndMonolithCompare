# MikroTez — Monolit vs Mikroservis Performans Karsilastirmasi

5.372.185 kayitlik `DT_TEZ.GecisKayit` tablosu uzerinde **klasik monolitik Web API** ile
**mikroservis mimarisi**ni (YARP Gateway + 3 servis) ayni veritabanina, ayni endpoint
sozlesmesi ile baglayip NBomber ile yuk altinda karsilastirir.

Detayli tasarim icin [plan.md](./plan.md).

## Gereksinimler

- **.NET 10 SDK** (`dotnet --version` -> 10.0.103)
- **SQL Server Express 2022** (`localhost\SQLEXPRESS`, Windows Authentication)
- Hazir **`DT_TEZ`** veritabani, **`dbo.GecisKayit`** tablosu (5.372.185 satir)
- Windows + PowerShell 5.1+

Tum projelerde `appsettings.json` icindeki baglanti cumlesi:
```
Server=localhost\SQLEXPRESS;Database=DT_TEZ;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;
```
Farkli sunucu/instance icin bu satiri 4 dosyada guncelle (Monolith.Api, QueryService, AggregationService, DataSeeder).

## Veri Modeli — `dbo.GecisKayit`

Tek tablo, 5.372.185 satir. Lookup tablosu yok.

| Kolon | Tip | Aciklama |
|-------|-----|----------|
| SiraNo | `int` (PK) | Benzersiz kayit numarasi |
| PersonelID | `int NULL` | Personel kimligi |
| TerminalNo | `int NULL` | Kapi / terminal numarasi |
| Tarih | `datetime NULL` | Gecis tarihi (range query'lerin filtrelendigi kolon) |
| GecisTip | `varchar(50) NULL` | Gecis tipi (bu veri setinde tamamen NULL) |
| KayitTar | `datetime NULL` | Kayit olusturma zamani |
| Saat | `varchar(10) NULL` | Serbest format saat |
| CardID | `varchar(50) NULL` | Kart numarasi |
| TcNo | `varchar(50) NULL` | TC Kimlik No |

## Kurulum ve Calistirma

```powershell
# 1) Tum solution'u build et
dotnet build MikroTez.slnx

# 2) GecisKayit dolu. Performans icin indeks + columnstore + UPDATE STATISTICS kur
./scripts/seed-data.ps1

# 3a) Monolit API'yi baslat (port 5000)
./scripts/run-monolith.ps1
# -> http://localhost:5000/swagger

# 3b) VEYA 4 mikroservisi paralel baslat (4 ayri pencere acar)
./scripts/run-microservices.ps1
# Gateway -> http://localhost:5100

# 4) Benchmark (ilgili API ayaktayken)
./scripts/run-benchmark.ps1 -Target monolith
./scripts/run-benchmark.ps1 -Target microservices

# 5) Iki kosudan sonra yan yana karsilastirma raporu
./scripts/compare-results.ps1 -Open
# -> tests/MikroTez.LoadTests/reports/karsilastirma-<tarih>.md  (+ .html)
```

> Port haritasi: **monolit = 5000**, **mikroservis Gateway = 5100**, alt servisler 5101/5102/5103.
> `-Target microservices` koşulurken Gateway yine `localhost:5100`'dur (5000 değil).

> **Ipucu:** Indeks **oncesi ve sonrasi** ayri ayri benchmark alirsan sunuma "5.3M satirda indeks etkisi" gibi ekstra bir boyut eklenir.

## Mimari

```
Monolit (tek suret, port 5000)
  Controllers -> EF Core -> SQL Server
  IMemoryCache (in-proc)

Mikroservis (4 suret):
  Gateway (YARP, 5100)
    /api/gecisler/**   -> QueryService       (Dapper, 5101)
    /api/istatistik/** -> AggregationService (Dapper, 5102)
    /cache/**          -> CacheService       (IMemoryCache, 5103)
  QueryService "son-gecis" endpoint'inde CacheService'i HTTP ile sorar.
```

Iki mimari de **ayni DB**'yi kullanir — olcmek istedigimiz iletisim overhead'i, veri bolumlemesi degil.

## Endpoint'ler (her iki mimaride ayni)

| Method | Path | Aciklama | Sorgu Tipi |
|--------|------|----------|------------|
| GET | `/api/gecisler/{siraNo}` | Tek kayit | Point lookup |
| GET | `/api/gecisler/personel/{personelId}?baslangic&bitis&sayfa&boyut` | Personelin gecis gecmisi | Range |
| GET | `/api/gecisler/terminal/{terminalNo}?baslangic&bitis&sayfa&boyut` | Bir terminalin gecisleri | Range |
| GET | `/api/gecisler/ara?tcNo&cardId&baslangic&bitis` | TcNo / CardID ile arama | LIKE + range |
| GET | `/api/gecisler/son-gecis/{personelId}` | Personelin son gecisi | Point (cache adayi) |
| GET | `/api/istatistik/gunluk?baslangic&bitis` | Gunluk toplam | Aggregation |
| GET | `/api/istatistik/terminal?baslangic&bitis` | Terminal bazinda toplam | Aggregation + GROUP BY |

## Proje Yapisi

```
src/
  Shared/
    MikroTez.Contracts           # API DTO'lari (paylasimli)
    MikroTez.Data                # EF DbContext + GecisKayit entity
  Monolith/
    MikroTez.Monolith.Api        # Port 5000 — tek suret (EF Core + IMemoryCache)
  Microservices/
    MikroTez.Gateway             # Port 5100 — YARP reverse proxy
    MikroTez.QueryService        # Port 5101 — Dapper
    MikroTez.AggregationService  # Port 5102 — Dapper GROUP BY
    MikroTez.CacheService        # Port 5103 — IMemoryCache KV
tools/
  MikroTez.DataSeeder            # Hazir tabloya indeks/columnstore/STATISTICS kurucusu
tests/
  MikroTez.LoadTests             # NBomber 5 senaryo (DB'den gercek ID araligi okur)
scripts/                         # seed / run / benchmark PowerShell yardimcilari
```

## Karsilastirma Nasil Yapilir (Adim Adim)

Amac: ayni yuku once monolit API'ye, sonra mikroservis API'ye atip NBomber raporlarini
yan yana karsilastirmak. Karsilastirmanin **adil** olmasi icin ayni DB, ayni endpoint
sozlesmesi, ayni yuk; tek fark mimari.

### 0) On hazirlik (tek seferlik) — **MUTLAKA YAP**

```powershell
# Solution'i build et
dotnet build MikroTez.slnx -c Release

# *** ZORUNLU *** Indeks + columnstore + UPDATE STATISTICS kur
# Bu adim atlanirsa benchmark'ta yuzlerce SQL Execution Timeout alirsin.
./scripts/seed-data.ps1
```

> **Ipucu:** "Indekssiz vs indeksli" ek bir karsilastirma istersen once indekssiz halde
> `./scripts/run-benchmark.ps1` calistir, sonra seed-data'yi calistirip tekrarla.
> Bu ekstra bir eksen olusturur (mimari + indeks); sunumda guclu bir gorsel verir.

> **Indeks dogrulama:** Monolit API ayaga kalktigi anda startup loglarinda
> `GecisKayit indeksleri tam — yuk testi icin hazir.` mesaji bekleniyor. Onun yerine
> `indekslerin bir veya birkaci eksik` uyarisi varsa `seed-data.ps1` calistirilmamis demektir.

### 1) Monolit olculmesi

```powershell
# Yeni pencerede — ve dev tools / tarayici / agir programlari kapat
./scripts/run-monolith.ps1
```

API ayakta iken (Swagger: http://localhost:5000/swagger) **baska pencerede** benchmark'i baslat:

```powershell
./scripts/run-benchmark.ps1 -Target monolith
```

NBomber 5 senaryoyu toplam ~6 dakika boyunca kosar.
Sonunda otomatik rapor uretir: `tests/MikroTez.LoadTests/reports/monolith-YYYYMMDD-HHMMSS/`

`report.html` dosyasini taraicida ac; ekran goruntusu al veya P50/P95 degerlerini
asagidaki sonuc tablosuna yaz.

Monolit'i durdur (Ctrl+C).

### 2) Mikroservis olculmesi

**Monolit kapali oldugundan emin ol** (port 5000 bos olmali — yoksa DB ve CPU'yu
paylasip sonuclari bozarlar). Sonra:

```powershell
./scripts/run-microservices.ps1
```

Bu script 4 ayri pencere acar (Cache -> Query -> Aggregation -> Gateway sirasiyla).
Her dort pencere de "Now listening on" yazdiktan sonra **ayri bir pencerede**:

```powershell
./scripts/run-benchmark.ps1 -Target microservices
```

Rapor: `tests/MikroTez.LoadTests/reports/microservices-YYYYMMDD-HHMMSS/`

Bittiginde 4 servisin penceresinde de Ctrl+C ile kapat.

### 3) Raporlari okuma

Her `report.html` icinde senaryo basina su metrikler var:

- **ok** / **failed** — hata olmamali (varsa yorumlamadan once sebebini bul; DB kilit, timeout, vs.)
- **request/sec** — saniyedeki basarili istek
- **latency ms**: `min · mean · p50 · p75 · p95 · p99 · max` — **p95 ve p99** asil onemli olanlar
- **data transfer** — network hacmi (protokol karsilastirmasi icin)

Tez/sunum icin **p50** ortalamayi, **p95** ise "tail latency"yi gosterir; ikisini birlikte yorumla.

### 4) Otomatik karsilastirma raporu

Iki kosu da bittikten sonra:

```powershell
./scripts/compare-results.ps1 -Open
```

Script:
- En son `monolith-*` ve `microservices-*` kosularini bulur
- Her kosunun ucundeki `summary.csv` dosyasini okur
- Yan yana karsilastirma uretir: `tests/MikroTez.LoadTests/reports/karsilastirma-<timestamp>.md` ve `.html`
- HTML'de mikroservisin daha hizli oldugu hucreler **yesil**, monolitin daha hizli oldugu hucreler **kirmizi** boyanir
- `-Open` parametresi HTML'i tarayicida acar

`run-benchmark.ps1 -Target both` cagirilirsa bu adim **otomatik** calisir
(devre disi birakmak icin: `-NoCompare`).

Manuel okumak istersen ornek cikti (NBomber konsol ozetinden):

```
Monolith  S1_point_lookup   ok: 11875   rps: 197.9   p50: 8ms    p95: 22ms
Micro     S1_point_lookup   ok: 11832   rps: 197.2   p50: 13ms   p95: 41ms
```

Fark sutunu: P50'de `13 - 8 = +5ms (%62.5)`; P95'te `41 - 22 = +19ms (%86)`.
Yorum: single-instance'ta gateway + HTTP hop'u P95'te ~19ms tail ekliyor.

### 5) Sunumda/raporda isleme

Her senaryo icin 3 slayt onerilir:
1. **Senaryo aciklamasi** (hangi endpoint, hangi yuk)
2. **Iki mimariden HTML rapor ekran goruntusu** yan yana
3. **Yorum**: sayisal fark + sebebi (ornek: "gateway hop'u", "cache'in kaybi", "DB-bound")

### Ipuclari

- **Arka plan islerini kapat** (Teams, Docker, derleyiciler). NBomber ve API'ler tek makineyi paylasiyor; dis yuk sonuclari sallar.
- Ayni senaryo icin **en az 2 kez kos** ve ortalayip yaz — ilk run "warm-up" etkisini tasir.
- **Saat dilimleri**: LoadTests `DateTime.Now` kullanir; iki run'u birbirine yakin (ayni gun, ayni saat kusagi) yap.
- **CPU/RAM izleme**: Task Manager / Process Explorer ile API sureclerini izle; mikroservis 4 sureci ayri ayri yer — bu da "dagitik sistem maliyeti" anlatisi icin veri.
- NBomber raporlari isim cakismasini onlemek icin timestamp alir; her run yeni klasor uretir. Karsilastirma bittiginde iki klasoru yanyana koy.
- **WSAENOBUFS / "yeterli arabellek alani yok" hatasi**: NBomber HttpClient'i tek instance ve `SocketsHttpHandler` (256 keep-alive baglanti) kullaniyor; bu hata genelde uretmez. Hala alirsan: `netsh int ipv4 show dynamicport tcp` ile ephemeral port araligini kontrol et; gerekirse `netsh int ipv4 set dynamicport tcp start=10000 num=55000` ile genislet (yonetici cmd).
- **`(localhost:5000)` hatasi mikroservis kosusunda**: Mikroservis Gateway 5000'de DEGIL **5100**'dedir. `run-benchmark.ps1` artik port sagligini kontrol edip yanlis kosuda atlar.
- **"Yurutme Zaman Asimi Suresi Doldu" / SqlException 258**: Indeksler eksik. `seed-data.ps1`'i calistir. Kontrol icin Monolith.Api startup logunda `GecisKayit indeksleri tam` mesajini ara. Pool da default 100'den 300'e cikarildi, EF/Dapper command timeout 30 -> 120 sn.

## Rapor Icerigi

Her benchmark kosusunda `tests/MikroTez.LoadTests/reports/<etiket>-<timestamp>/` altinda:

| Dosya | Icerik |
|-------|--------|
| `report.html` | NBomber'in standard detayli raporu — senaryo basina latency dagilimi, request grafikleri |
| `report.txt` | Konsol formatinda ozet |
| `*.csv` | NBomber'in ham csv ciktilari |
| `summary.csv` | **Sade ozet** — senaryo, ok, fail, rps, p50/p75/p95/p99/min/max/mean |
| `meta.json` | Sistem bilgisi (OS, CPU, RAM, .NET), DB bilgisi (toplam kayit, distinct personel/terminal, tarih araligi), kosu CPU/RAM ortalamalari |
| `process-stats.csv` | API + SQL Server sureclerinin 2 saniyede bir CPU/RAM ornekleri (zaman serisi) |

`scripts/compare-results.ps1` iki kosunun `summary.csv` + `meta.json` dosyalarini birlestirip
karsilastirma raporu uretir; raporda **test ortami, veri ozeti, sistem kullanimi (ort/max CPU+RAM)**
ve performans tablolari yer alir. HTML versiyonda mikroservisin daha hizli oldugu hucreler **yesil**,
monolitin hizli oldugu hucreler **kirmizi** boyanir.

---

## Benchmark Senaryolari

LoadTests basladiginda DT_TEZ'e baglanip **gercek PersonelID / TerminalNo / MaxSiraNo**
araligini okur ve senaryolarda bu degerleri rastgele secer.

| # | Senaryo | Hedef Endpoint | Yuk | Sure |
|---|---------|----------------|-----|------|
| S1 | Point lookup | `/api/gecisler/{siraNo}` | 200 req/s | 60 sn |
| S2 | Personel range | `/api/gecisler/personel/{id}?baslangic&bitis` | 100 req/s | 60 sn |
| S3 | Aggregation | `/api/istatistik/gunluk?baslangic&bitis` | 30 req/s | 60 sn |
| S4 | Mixed (%60 S1, %30 S2, %10 S3) | Karma | ramp 0->300 | 90 sn |
| S5 | Cache stress | `/api/gecisler/son-gecis/{id}` (50 sicak personel) | 500 req/s | 60 sn |

Raporlar HTML + CSV olarak `tests/MikroTez.LoadTests/reports/<etiket>-<timestamp>/` altinda birikir.

## Sonuclar

Benchmark'tan sonra doldurulacak:

| Senaryo | Monolit P50 | Monolit P95 | Microservices P50 | Microservices P95 | Fark |
|---------|-------------|-------------|-------------------|-------------------|------|
| S1 Point | ... | ... | ... | ... | ... |
| S2 Range | ... | ... | ... | ... | ... |
| S3 Agg   | ... | ... | ... | ... | ... |
| S4 Mixed | ... | ... | ... | ... | ... |
| S5 Cache | ... | ... | ... | ... | ... |

### Yorumlama notlari

- **Tek instance'ta** mikroservis mimarisi monolitden **daha yavas** gorunur: Gateway hop'u ve HTTP cache cagrisi ek latency ekler.
- Mikroservisin avantaji **yatay olceklemede** ve **sorumluluk ayriminda** ortaya cikar — bu demo tek instance / tek makine oldugu icin o ekseni olcmez.
- **Aggregation** senaryolarinda fark kaybolur: is DB-bound, HTTP hop'u golgeler.
- **Cache stress** senaryosu, monolit icin in-proc `IMemoryCache`, mikroservis icin ek HTTP hop oldugundan en net farki burada verir.
