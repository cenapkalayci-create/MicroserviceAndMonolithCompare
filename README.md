# MikroTez — Monolit vs Mikroservis Performans Karşılaştırması

5.372.185 kayıtlık `DT_TEZ.GecisKayit` tablosu üzerinde **klasik monolitik Web API** ile
**mikroservis mimarisi**ni (YARP Gateway + 3 servis) aynı veritabanına, aynı endpoint
sözleşmesi ile bağlayıp NBomber ile yük altında karşılaştırır.

Detaylı tasarım için [plan.md](./plan.md).

## Gereksinimler

- **.NET 10 SDK** (`dotnet --version` -> 10.0.103)
- **SQL Server Express 2022** (`localhost\SQLEXPRESS`, Windows Authentication)
- Hazır **`DT_TEZ`** veritabanı, **`dbo.GecisKayit`** tablosu (5.372.185 satır)
- Windows + PowerShell 5.1+

Tüm projelerde `appsettings.json` içindeki bağlantı cümlesi:
```
Server=localhost\SQLEXPRESS;Database=DT_TEZ;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;
```
Farklı sunucu/instance için bu satırı 4 dosyada güncelle (Monolith.Api, QueryService, AggregationService, DataSeeder).

## Veri Modeli — `dbo.GecisKayit`

Tek tablo, 5.372.185 satır. Lookup tablosu yok.

| Kolon | Tip | Açıklama |
|-------|-----|----------|
| SiraNo | `int` (PK) | Benzersiz kayıt numarası |
| PersonelID | `int NULL` | Personel kimliği |
| TerminalNo | `int NULL` | Kapı / terminal numarası |
| Tarih | `datetime NULL` | Geçiş tarihi (range query'lerin filtrelendiği kolon) |
| GecisTip | `varchar(50) NULL` | Geçiş tipi (bu veri setinde tamamen NULL) |
| KayitTar | `datetime NULL` | Kayıt oluşturma zamanı |
| Saat | `varchar(10) NULL` | Serbest format saat |
| CardID | `varchar(50) NULL` | Kart numarası |
| TcNo | `varchar(50) NULL` | TC Kimlik No |

## Kurulum ve Çalıştırma

```powershell
# 1) Tüm solution'u build et
dotnet build MikroTez.slnx

# 2) GecisKayit dolu. Performans için indeks + columnstore + UPDATE STATISTICS kur
./scripts/seed-data.ps1

# 3a) Monolit API'yi başlat (port 5000)
./scripts/run-monolith.ps1
# -> http://localhost:5000/swagger

# 3b) VEYA 4 mikroservisi paralel başlat (4 ayrı pencere açar)
./scripts/run-microservices.ps1
# Gateway -> http://localhost:5100

# 4) Benchmark (ilgili API ayaktayken)
./scripts/run-benchmark.ps1 -Target monolith
./scripts/run-benchmark.ps1 -Target microservices

# 5) İki koşudan sonra yan yana karşılaştırma raporu
./scripts/compare-results.ps1 -Open
# -> tests/MikroTez.LoadTests/reports/karsilastirma-<tarih>.md  (+ .html)
```

> Port haritası: **monolit = 5000**, **mikroservis Gateway = 5100**, alt servisler 5101/5102/5103.
> `-Target microservices` koşulurken Gateway yine `localhost:5100`'dür (5000 değil).

> **İpucu:** İndeks **öncesi ve sonrası** ayrı ayrı benchmark alırsan sunuma "5.3M satırda indeks etkisi" gibi ekstra bir boyut eklenir.

## Mimari

```
Monolit (tek süret, port 5000)
  Controllers -> EF Core -> SQL Server
  IMemoryCache (in-proc)

Mikroservis (4 süret):
  Gateway (YARP, 5100)
    /api/gecisler/**   -> QueryService       (Dapper, 5101)
    /api/istatistik/** -> AggregationService (Dapper, 5102)
    /cache/**          -> CacheService       (IMemoryCache, 5103)
  QueryService "son-gecis" endpoint'inde CacheService'i HTTP ile sorar.
```

İki mimari de **aynı DB**'yi kullanır — ölçmek istediğimiz iletişim overhead'i, veri bölümlenmesi değil.

## Endpoint'ler (her iki mimaride aynı)

| Method | Path | Açıklama | Sorgu Tipi |
|--------|------|----------|------------|
| GET | `/api/gecisler/{siraNo}` | Tek kayıt | Point lookup |
| GET | `/api/gecisler/personel/{personelId}?baslangic&bitis&sayfa&boyut` | Personelin geçiş geçmişi | Range |
| GET | `/api/gecisler/terminal/{terminalNo}?baslangic&bitis&sayfa&boyut` | Bir terminalin geçişleri | Range |
| GET | `/api/gecisler/ara?tcNo&cardId&baslangic&bitis` | TcNo / CardID ile arama | LIKE + range |
| GET | `/api/gecisler/son-gecis/{personelId}` | Personelin son geçişi | Point (cache adayı) |
| GET | `/api/istatistik/gunluk?baslangic&bitis` | Günlük toplam | Aggregation |
| GET | `/api/istatistik/terminal?baslangic&bitis` | Terminal bazında toplam | Aggregation + GROUP BY |

## Proje Yapısı

```
src/
  Shared/
    MikroTez.Contracts           # API DTO'ları (paylaşımlı)
    MikroTez.Data                # EF DbContext + GecisKayit entity
  Monolith/
    MikroTez.Monolith.Api        # Port 5000 — tek süret (EF Core + IMemoryCache)
  Microservices/
    MikroTez.Gateway             # Port 5100 — YARP reverse proxy
    MikroTez.QueryService        # Port 5101 — Dapper
    MikroTez.AggregationService  # Port 5102 — Dapper GROUP BY
    MikroTez.CacheService        # Port 5103 — IMemoryCache KV
tools/
  MikroTez.DataSeeder            # Hazır tabloya indeks/columnstore/STATISTICS kurucusu
tests/
  MikroTez.LoadTests             # NBomber 5 senaryo (DB'den gerçek ID aralığı okur)
scripts/                         # seed / run / benchmark PowerShell yardımcıları
```

## Karşılaştırma Nasıl Yapılır (Adım Adım)

Amaç: aynı yükü önce monolit API'ye, sonra mikroservis API'ye atıp NBomber raporlarını
yan yana karşılaştırmak. Karşılaştırmanın **adil** olması için aynı DB, aynı endpoint
sözleşmesi, aynı yük; tek fark mimari.

### 0) Ön hazırlık (tek seferlik) — **MUTLAKA YAP**

```powershell
# Solution'i build et
dotnet build MikroTez.slnx -c Release

# *** ZORUNLU *** İndeks + columnstore + UPDATE STATISTICS kur
# Bu adım atlanırsa benchmark'ta yüzlerce SQL Execution Timeout alırsın.
./scripts/seed-data.ps1
```

> **İpucu:** "İndekssiz vs indeksli" ek bir karşılaştırma istersen önce indekssiz halde
> `./scripts/run-benchmark.ps1` çalıştır, sonra seed-data'yı çalıştırıp tekrarla.
> Bu ekstra bir eksen oluşturur (mimari + indeks); sunumda güçlü bir görsel verir.

> **İndeks doğrulama:** Monolit API ayağa kalktığı anda startup loglarında
> `GecisKayit indeksleri tam — yük testi için hazır.` mesajı bekleniyor. Onun yerine
> `indekslerin bir veya birkaçı eksik` uyarısı varsa `seed-data.ps1` çalıştırılmamış demektir.

### 1) Monolit ölçülmesi

```powershell
# Yeni pencerede — ve dev tools / tarayıcı / ağır programları kapat
./scripts/run-monolith.ps1
```

API ayakta iken (Swagger: http://localhost:5000/swagger) **başka pencerede** benchmark'ı başlat:

```powershell
./scripts/run-benchmark.ps1 -Target monolith
```

NBomber 5 senaryoyu toplam ~6 dakika boyunca koşar.
Sonunda otomatik rapor üretir: `tests/MikroTez.LoadTests/reports/monolith-YYYYMMDD-HHMMSS/`

`report.html` dosyasını tarayıcıda aç; ekran görüntüsü al veya P50/P95 değerlerini
aşağıdaki sonuç tablosuna yaz.

Monolit'i durdur (Ctrl+C).

### 2) Mikroservis ölçülmesi

**Monolit kapalı olduğundan emin ol** (port 5000 boş olmalı — yoksa DB ve CPU'yu
paylaşıp sonuçları bozarlar). Sonra:

```powershell
./scripts/run-microservices.ps1
```

Bu script 4 ayrı pencere açar (Cache -> Query -> Aggregation -> Gateway sırasıyla).
Her dört pencere de "Now listening on" yazdıktan sonra **ayrı bir pencerede**:

```powershell
./scripts/run-benchmark.ps1 -Target microservices
```

Rapor: `tests/MikroTez.LoadTests/reports/microservices-YYYYMMDD-HHMMSS/`

Bittiğinde 4 servisin penceresinde de Ctrl+C ile kapat.

### 3) Raporları okuma

Her `report.html` içinde senaryo başına şu metrikler var:

- **ok** / **failed** — hata olmamalı (varsa yorumlamadan önce sebebini bul; DB kilit, timeout, vs.)
- **request/sec** — saniyedeki başarılı istek
- **latency ms**: `min · mean · p50 · p75 · p95 · p99 · max` — **p95 ve p99** asıl önemli olanlar
- **data transfer** — network hacmi (protokol karşılaştırması için)

Tez/sunum için **p50** ortalamayı, **p95** ise "tail latency"yi gösterir; ikisini birlikte yorumla.

### 4) Otomatik karşılaştırma raporu

İki koşu da bittikten sonra:

```powershell
./scripts/compare-results.ps1 -Open
```

Script:
- En son `monolith-*` ve `microservices-*` koşularını bulur
- Her koşunun ucundaki `summary.csv` dosyasını okur
- Yan yana karşılaştırma üretir: `tests/MikroTez.LoadTests/reports/karsilastirma-<timestamp>.md` ve `.html`
- HTML'de mikroservisin daha hızlı olduğu hücreler **yeşil**, monolitin daha hızlı olduğu hücreler **kırmızı** boyanır
- `-Open` parametresi HTML'i tarayıcıda açar

`run-benchmark.ps1 -Target both` çağrılırsa bu adım **otomatik** çalışır
(devre dışı bırakmak için: `-NoCompare`).

Manuel okumak istersen örnek çıktı (NBomber konsol özetinden):

```
Monolith  S1_point_lookup   ok: 11875   rps: 197.9   p50: 8ms    p95: 22ms
Micro     S1_point_lookup   ok: 11832   rps: 197.2   p50: 13ms   p95: 41ms
```

Fark sütunu: P50'de `13 - 8 = +5ms (%62.5)`; P95'te `41 - 22 = +19ms (%86)`.
Yorum: single-instance'ta gateway + HTTP hop'u P95'te ~19ms tail ekliyor.

### 5) Sunumda/raporda işleme

Her senaryo için 3 slayt önerilir:
1. **Senaryo açıklaması** (hangi endpoint, hangi yük)
2. **İki mimariden HTML rapor ekran görüntüsü** yan yana
3. **Yorum**: sayısal fark + sebebi (örnek: "gateway hop'u", "cache'in kaybı", "DB-bound")

### İpuçları

- **Arka plan işlerini kapat** (Teams, Docker, derleyiciler). NBomber ve API'ler tek makineyi paylaşıyor; dış yük sonuçları sallar.
- Aynı senaryo için **en az 2 kez koş** ve ortalayıp yaz — ilk run "warm-up" etkisini taşır.
- **Saat dilimleri**: LoadTests `DateTime.Now` kullanır; iki run'u birbirine yakın (aynı gün, aynı saat kuşağı) yap.
- **CPU/RAM izleme**: Task Manager / Process Explorer ile API süreçlerini izle; mikroservis 4 süreci ayrı ayrı yer — bu da "dağıtık sistem maliyeti" anlatısı için veri.
- NBomber raporları isim çakışmasını önlemek için timestamp alır; her run yeni klasör üretir. Karşılaştırma bittiğinde iki klasörü yanyana koy.
- **WSAENOBUFS / "yeterli arabellek alanı yok" hatası**: NBomber HttpClient'i tek instance ve `SocketsHttpHandler` (256 keep-alive bağlantı) kullanıyor; bu hata genelde üretmez. Hala alırsan: `netsh int ipv4 show dynamicport tcp` ile ephemeral port aralığını kontrol et; gerekirse `netsh int ipv4 set dynamicport tcp start=10000 num=55000` ile genişlet (yönetici cmd).
- **`(localhost:5000)` hatası mikroservis koşusunda**: Mikroservis Gateway 5000'de DEĞİL **5100**'dedir. `run-benchmark.ps1` artık port sağlığını kontrol edip yanlış koşuda atlar.
- **"Yürütme Zaman Aşımı Süresi Doldu" / SqlException 258**: İndeksler eksik. `seed-data.ps1`'i çalıştır. Kontrol için Monolith.Api startup logunda `GecisKayit indeksleri tam` mesajını ara. Pool da default 100'den 300'e çıkarıldı, EF/Dapper command timeout 30 -> 120 sn.

## Rapor İçeriği

Her benchmark koşusunda `tests/MikroTez.LoadTests/reports/<etiket>-<timestamp>/` altında:

| Dosya | İçerik |
|-------|--------|
| `report.html` | NBomber'in standart detaylı raporu — senaryo başına latency dağılımı, request grafikleri |
| `report.txt` | Konsol formatında özet |
| `*.csv` | NBomber'in ham csv çıktıları |
| `summary.csv` | **Sade özet** — senaryo, ok, fail, rps, p50/p75/p95/p99/min/max/mean |
| `meta.json` | Sistem bilgisi (OS, CPU, RAM, .NET), DB bilgisi (toplam kayıt, distinct personel/terminal, tarih aralığı), koşu CPU/RAM ortalamaları |
| `process-stats.csv` | API + SQL Server süreçlerinin 2 saniyede bir CPU/RAM örnekleri (zaman serisi) |

`scripts/compare-results.ps1` iki koşunun `summary.csv` + `meta.json` dosyalarını birleştirip
karşılaştırma raporu üretir; raporda **test ortamı, veri özeti, sistem kullanımı (ort/max CPU+RAM)**
ve performans tabloları yer alır. HTML versiyonda mikroservisin daha hızlı olduğu hücreler **yeşil**,
monolitin hızlı olduğu hücreler **kırmızı** boyanır.

---

## Benchmark Senaryoları

LoadTests başladığında DT_TEZ'e bağlanıp **gerçek PersonelID / TerminalNo / MaxSiraNo**
aralığını okur ve senaryolarda bu değerleri rastgele seçer.

| # | Senaryo | Hedef Endpoint | Yük | Süre |
|---|---------|----------------|-----|------|
| S1 | Point lookup | `/api/gecisler/{siraNo}` | 200 req/s | 60 sn |
| S2 | Personel range | `/api/gecisler/personel/{id}?baslangic&bitis` | 100 req/s | 60 sn |
| S3 | Aggregation | `/api/istatistik/gunluk?baslangic&bitis` | 30 req/s | 60 sn |
| S4 | Mixed (%60 S1, %30 S2, %10 S3) | Karma | ramp 0->300 | 90 sn |
| S5 | Cache stress | `/api/gecisler/son-gecis/{id}` (50 sıcak personel) | 500 req/s | 60 sn |

Raporlar HTML + CSV olarak `tests/MikroTez.LoadTests/reports/<etiket>-<timestamp>/` altında birikir.

## Sonuçlar

Benchmark'tan sonra doldurulacak:

| Senaryo | Monolit P50 | Monolit P95 | Microservices P50 | Microservices P95 | Fark |
|---------|-------------|-------------|-------------------|-------------------|------|
| S1 Point | ... | ... | ... | ... | ... |
| S2 Range | ... | ... | ... | ... | ... |
| S3 Agg   | ... | ... | ... | ... | ... |
| S4 Mixed | ... | ... | ... | ... | ... |
| S5 Cache | ... | ... | ... | ... | ... |

### Yorumlama notları

- **Tek instance'ta** mikroservis mimarisi monolitden **daha yavaş** görünür: Gateway hop'u ve HTTP cache çağrısı ek latency ekler.
- Mikroservisin avantajı **yatay ölçeklemede** ve **sorumluluk ayrımında** ortaya çıkar — bu demo tek instance / tek makine olduğu için o ekseni ölçmez.
- **Aggregation** senaryolarında fark kaybolur: iş DB-bound, HTTP hop'u gölgeler.
- **Cache stress** senaryosu, monolit için in-proc `IMemoryCache`, mikroservis için ek HTTP hop olduğundan en net farkı burada verir.
