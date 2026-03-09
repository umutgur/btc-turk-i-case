# Interview Hazirlik Dokumani

Bu dokuman, Kripto Fiyat Alarm Sistemi case'i uzerinden sorulabilecek teknik sorulari, beklenen cevaplari ve muhtemel takip sorularini icerir.

---

## 1. Mimari Kararlar

### S: Neden Repository / Service layer kullanmadiniz?

Entity Framework Core zaten bir Unit of Work + Repository pattern implementasyonudur. `DbContext` Unit of Work, `DbSet<T>` ise Repository gorevi gorur. Ek bir repository katmani eklemek:
- Gereksiz soyutlama (EF Core'un sunduklari uzerine ince bir wrapper)
- Daha fazla dosya ve boilerplate kod
- EF Core'un IQueryable, change tracking gibi guclu ozelliklerini gizleme riski

BtcTurk Developer Handbook'ta da acikca repository layer kullanilmamasi belirtilmis. Controller'lar dogrudan `AlarmDbContext` uzerinden calisir.

**Takip: "Peki buyuk projelerde de boyle mi yaparsiniz?"**

Buyuk projelerde domain logic karmasiklastikca bir service/application layer anlamli olabilir. Ama bu case'de is mantigi basit (alarm olustur, tetikle, bildir) ve controller icinde kalmasi yeterli. Over-engineering'den kacinmak onemli — ihtiyac duyuldugunda refactor edilebilir (YAGNI prensibi).

---

### S: Neden event-driven mimari tercih ettiniz? Polling ile de yapabilirdiniz.

**Polling yaklasimi:** Bir BackgroundService her X saniyede DB'deki tum aktif alarmlari cekerdi, fiyatla karsilastirirdi. Sorunlari:
- Gereksiz DB yuku — fiyat degismese bile surekli sorgu
- Gecikme — polling araligi kadar gecikme (orn. 10sn aralikliysa ortalama 5sn gecikme)
- Olceklenebilirlik sorunu — alarm sayisi arttikca her polling cycle agirlasiyor

**Event-driven yaklasimi:** Fiyat degistiginde event olusuyor, sadece o sembolun alarmlari kontrol ediliyor. Avantajlari:
- Dusuk latency — fiyat geldiginde aninda kontrol
- Verimlilik — sadece ilgili sembolun alarmlari sorgulanir
- Decoupling — PriceGenerator ve AlarmChecker birbirinden bagimsiz, MassTransit uzerinden iletisir
- Olceklenebilirlik — consumer sayisi arttirilabilir

**Takip: "RabbitMQ yerine neden Kafka veya Redis Streams kullanmadiniz?"**

RabbitMQ bu senaryoya uygun cunku:
- Mesaj islendikten sonra kuyruktan kaldirilir (task queue semantigi)
- Tek consumer yeterli, partitioning'e gerek yok
- Built-in ack/nack mekanizmasi ile at-least-once delivery
- Case gereksinimi RabbitMQ'ydu

Kafka, event sourcing veya coklu consumer'in ayni mesaji farkli sekillerde islemesi gereken senaryolarda daha uygun (event log semantigi). Bu case'de overkill olurdu.

---

### S: Neden MassTransit kullandiniz? RabbitMQ.Client ile dogrudan calismak daha performansli degil mi?

MassTransit, ham RabbitMQ.Client uzerine onemli avantajlar saglar:

**MassTransit avantajlari:**
- **Consumer lifecycle**: DI scope olusturma otomatik, `IServiceScopeFactory` gerekmez. MassTransit her mesaj icin yeni scope acar, scoped DbContext dogal olarak calisir.
- **Typed messaging**: `IConsumer<PriceUpdated>` gibi strongly-typed interface'ler. Serialize/deserialize otomatik. Manuel `byte[]` <-> JSON donusumu yok.
- **Error handling**: Basarisiz mesajlar otomatik `_error` queue'ya tasinir. Retry policy deklaratif olarak tanimlanabilir.
- **Exchange/Queue convention**: Mesaj tipine gore otomatik topoloji (`CryptoPriceAlarm.Api.Messages:PriceUpdated` exchange'i otomatik olusur).
- **Testability**: `InMemoryTestHarness` ile entegrasyon testleri kolayca yazilabilir.

**Performans farki:**
Teorik olarak raw client daha az overhead tasir ama:
- Fark mikrosaniye seviyesinde — bu case'de fiyat guncelleme 5 saniye aralikla geliyor
- Gelistirme suresi ve hata riski onemli olcude azalir
- Connection/channel yonetimi MassTransit tarafindan optimize edilir

**Takip: "MassTransit olmadan da ayni seyleri yapabilirdiniz, neden ek abstraction?"**

Dogru, ham client ile de yapilabilir (onceki versiyonda oyle yapildi). Ama MassTransit'e gecis ile:
- ~100 satir boilerplate kod (exchange declare, queue declare, bind, consumer setup, ack/nack) silindi
- Consumer'lar 30-40 satirlik POCO siniflar haline geldi
- `IServiceScopeFactory` injection kaldirildi — MassTransit scope'u kendi yonetiyor
- Hata durumunda mesaj kaybi riski azaldi (built-in error queue)

---

### S: Neden Fanout exchange kullandiniz? Direct veya Topic olabilir miydi?

MassTransit convention-based exchange topolojisi kullanir. Mesaj tipi exchange adi olur (`CryptoPriceAlarm.Api.Messages:PriceUpdated`). MassTransit default olarak fanout exchange olusturur.

Ileride yeni consumer eklemek kolaydir (orn. analytics servisi icin yeni `IConsumer<PriceUpdated>` yazilir, MassTransit otomatik yeni kuyruk olusturur, mevcut kod degismez).

---

## 2. Outbox/Inbox Pattern

### S: Outbox pattern'i neden eklediniz? Ne problemi cozuyor?

**Problem:** Alarm state degisikligi ve mesaj publish iki ayri islem. Biri basarili olup digeri basarisiz olursa tutarsizlik olusur:
- Mesaj publish + SaveChanges basarisiz = bildirim gonderilir ama alarm tetiklenmemis gorunur
- SaveChanges basarili + mesaj publish basarisiz = alarm tetiklenmis ama bildirim gitmez

**Outbox cozumu:** Alarm state ve OutboxMessage **ayni `SaveChangesAsync()` ile atomik olarak** yazilir. Ya ikisi birlikte commit olur, ya hicbiri olmaz. MassTransit'e publish ayri bir servis (OutboxPublisherService) tarafindan yapilir.

**Takip: "Outbox mesaji publish edilemezse ne olur?"**

OutboxPublisherService 1 saniye aralikla `IsPublished = false` kayitlari poll eder. Publish basarisiz olursa bir sonraki cycle'da tekrar dener. At-least-once delivery garantisi saglanir. Mesaj birden fazla kez publish edilebilir ama consumer tarafindaki Inbox pattern bunu handle eder.

**Takip: "Outbox tablosu buyurse ne olur?"**

Produksiyonda bir temizlik mekanizmasi gerekir. Secenekler:
- Scheduled job ile `IsPublished = true AND PublishedAt < 7 gun once` kayitlarini sil
- SQL Server'da table partitioning (tarih bazli)
- Retention policy ile eski kayitlari archive tablosuna tasi

Filtered index (`IsPublished = 0`) sayesinde poll sorgusu her zaman hizli kalir — tablo ne kadar buyurse buyusun, sadece publish edilmemis kayitlar taranir.

---

### S: Inbox pattern'i neden eklediniz?

At-least-once delivery garantisinde ayni mesaj birden fazla teslim edilebilir. Inbox pattern ile consumer tarafinda idempotency saglanir:

**Inbox cozumu:** Her mesajin benzersiz `MessageId`'si var. Consumer once `InboxMessages` tablosundan bu ID'yi kontrol eder:
- Varsa: Zaten islenmis, atla
- Yoksa: Isle, `InboxMessage` + `NotificationLog` ayni transaction'da kaydet

**Takip: "Race condition olabilir mi? Iki consumer ayni mesaji ayni anda islerse?"**

Evet, teorik olarak olabilir. Her iki consumer da `FindAsync` ile "yok" sonucu alip isleme baslar. Ama `SaveChangesAsync`'te biri basarili olur, digeri PK constraint violation alir (`DbUpdateException`). Kodda bu exception yakalanir — duplike kayit olusmaz.

---

### S: OutboxPublisher'da race condition olabilir mi? Iki instance ayni anda calisirsa?

Evet, bu ciddi bir sorundu. Cozum: **Redis distributed lock**.

**Mekanizma:**
1. `StringSetAsync("outbox-publisher-lock", instanceId, 30sn TTL, When.NotExists)` ile lock alinir
2. Sadece lock'u alan instance mesajlari publish eder
3. Islem bitince Lua script ile compare-and-delete: sadece kendi lock'unu siler
4. Lock alinamazsa cycle atlanir, 1 saniye sonra tekrar denenir
5. TTL ile crash durumunda lock otomatik serbest birakilir (30 saniye sonra)

**Lua script neden gerekli?**
GET + DEL iki ayri komut olarak atomik degil. Arada baska instance'in lock'u alinmis olabilir. Lua script Redis'te atomik calisir: "eger bu key'in degeri benim ID'm ise sil, degilse dokunma."

**Takip: "Redlock algoritmasini neden kullanmadiniz?"**

Redlock, birden fazla Redis instance'i uzerinde distributed lock saglar. Tek Redis instance'inda basit SET NX yeterli. Produksiyonda Redis Cluster/Sentinel kullaniliyorsa Redlock dusunulebilir.

---

### S: Outbox polling yerine CDC (Change Data Capture) veya Transaction Log Tailing kullanilabilir miydi?

Evet, daha gelismis alternatifler:

| Yaklasim | Avantaj | Dezavantaj |
|----------|---------|------------|
| **Polling (mevcut)** | Basit implementasyon, ek altyapi gerektirmez | 1sn latency, DB'ye surekli sorgu |
| **CDC (Debezium)** | Gercek zamanli, DB'ye ek yuk yok | Kafka + Debezium altyapisi gerekli, operasyonel karmasiklik |
| **Transaction Log Tailing** | Gercek zamanli | DB-specific, karmasik setup |

Bu case icin polling en uygun — basit, debug edilmesi kolay, ek altyapi gerektirmiyor. Produksiyonda yuksek throughput gerekirse CDC dusunulebilir.

---

## 3. Concurrency ve Thread Safety

### S: PriceStore neden Redis kullaniyor? Onceden ConcurrentDictionary vardi, neden degistirdiniz?

Ilk versiyonda `ConcurrentDictionary` kullaniliyordu. Redis'e gecis nedenleri:
- **Persistence**: Uygulama restart'inda fiyat verisi kaybolmaz
- **Horizontal scaling**: Birden fazla API instance'i ayni fiyat verisini gorur
- **Distributed cache**: Dedicated cache altyapisi ile diger servisler de fiyatlara erisebilir
- **TTL destegi**: Ileride fiyat verilerine TTL eklenerek eski veriler otomatik temizlenebilir

Redis Hash kullanilmaktadir: Tek bir `crypto:prices` key'i altinda `BTC`, `ETH`, `SOL` field'lari. `HSET` ile yazma, `HGET` ile tekil okuma, `HGETALL` ile toplu okuma yapilir.

**Takip: "ConcurrentDictionary de thread-safe'di, neden yetmedi?"**

Thread safety acisindan yeterliydi, ama in-memory olmanin sinirliliklari vardi. Tek instance'ta sorunsuz calisir, ancak birden fazla instance calistiginda her biri farkli fiyat gorebilir. Redis bu sorunu merkezi bir store ile cozer.

---

### S: LastPrice'i Redis'te saklamissiniz. Redis tarafinda network partition veya gecici erisim sorunu olursa ne olur?

Bu soru onemli cunku Redis burada hem **read path** hem de **write path** icinde:
- `PriceGeneratorService` yeni fiyati once Redis'e yazar, sonra `PriceUpdated` event'ini publish eder
- API tarafi guncel fiyati Redis'ten okur

**Mevcut implementasyonda olasi etki:**
- `HashSet` / `HashGet` cagrilari exception firlatirsa `PriceGeneratorService` akisi bozulur
- Fiyat Redis'e yazilamazsa publish satirina ulasilmaz; yani alarm pipeline'i da ilerlemez
- API instance Redis'e ulasamiyorsa `/prices` benzeri endpoint'ler stale veri donebilir veya hata verebilir

**Bu ne anlama geliyor?**
- Su anki tasarimda Redis "best effort cache" degil, fiilen sistemin calismasi icin kritik bir dependency
- Bu case icin kabul edilebilir, ama produksiyonda failure mode netlestirilmelidir

**Produksiyonda dusunulebilecek iyilestirmeler:**
- Retry + circuit breaker (Polly)
- Redis yazisi fail olsa bile event publish edilmeli mi, edilmemeli mi? Bu bir is kurali karari olmali
- Son fiyat icin local fallback cache tutulabilir
- Redis health check + degraded mode tanimlanabilir
- Gercek source of truth harici bir market data stream veya durable store olabilir

**Takip: "Siz olsaydiniz ne yapardiniz?"**

Bu senaryoda ben iki secenegi netlestirirdim:
- Redis sadece cache ise: Redis fail oldugunda event akisini durdurmaz, stale cache kabul edilir
- Redis source of truth ise: Redis yoksa sistem read-only / degraded moda gecer ve bu bilincli bir tercih olur

---

### S: AlarmCheckerConsumer'da ayni alarm iki kez tetiklenebilir mi? (RowVersion + Optimistic Concurrency)

Potansiyel senaryo: BTC = 95000 ve BTC = 95001 mesajlari neredeyse ayni anda iki farkli consumer instance'ina gelir. Ikisi de ayni alarmi DB'den okur (`IsTriggered = false`), ikisi de tetiklemeye calisir.

**Cozum: RowVersion (optimistic concurrency token)**

Alarm entity'de `byte[] RowVersion` property'si var, SQL Server `rowversion` tipiyle eslenir. Her UPDATE isleminde SQL Server bu degeri otomatik arttirir.

**Nasil calisir:**
1. Instance A, alarm'i okur (RowVersion = 0x00001)
2. Instance B, ayni alarm'i okur (RowVersion = 0x00001)
3. Instance A, SaveChanges yapar → basarili (RowVersion 0x00002 olur)
4. Instance B, SaveChanges yapar → `DbUpdateConcurrencyException` firlatilir (RowVersion uyusmuyor)
5. Instance B, exception'i yakalar, log yazar, entity'leri detach eder, devam eder

**Sonuc:** Ayni alarm kesinlikle iki kez tetiklenmez. Duplike bildirim onlenir.

**Takip: "Pessimistic lock (SELECT ... WITH UPDLOCK) da kullanilabilirdi, neden optimistic tercih ettiniz?"**

- Optimistic lock daha az kaynak tuketir — lock beklemesi yok
- Cakisma olasiligi dusuk (fiyat guncelleme 5 saniye aralikla)
- Pessimistic lock deadlock riski tasir
- EF Core'da RowVersion native olarak desteklenir, ekstra SQL gerekmez

---

## 4. EF Core ve Veritabani

### S: DbContext lifetime nedir? Neden Scoped?

`AddDbContext<T>` default olarak Scoped lifetime kullanir — her HTTP request icin yeni bir instance olusur. MassTransit consumer'larinda ise MassTransit otomatik scope olusturur — `IServiceScopeFactory` kullanmaya gerek yoktur.

OutboxPublisherService'te ise `IServiceScopeFactory.CreateScope()` ile manuel scope olusturuluyor cunku:
- BackgroundService Singleton olarak calisir
- Scoped service'i Singleton'dan dogrudan inject edemezsin (captive dependency)
- Her cycle icin yeni scope = yeni DbContext = temiz change tracker

---

### S: AsNoTracking neden GET endpoint'lerde kullaniliyor?

GET endpoint'leri (QueryAlarms, GetAlarm, QueryNotificationLogs) salt okuma yapar — entity'ler uzerinde degisiklik yapilmaz. `AsNoTracking()` ile:
- EF Core change tracking overhead'i kaldirilir
- Memory kullanimi azalir (ozellikle buyuk listeler icin)
- Sorgu performansi artar

PatchAlarm ve DeleteAlarm'da kullanilmaz cunku change tracking gerekli — entity uzerinde degisiklik yapilip `SaveChangesAsync()` ile commit edilir.

---

### S: Neden `Database.Migrate()` startup'ta cagriliyor? Produksiyonda da boyle mi yapilir?

Gelistirme ortaminda kolaylik icin. `docker compose up` yapinca migration otomatik uygulanir, manuel adim gerekmez.

**Produksiyonda onerilen yaklasimlar:**
- CI/CD pipeline icinde `dotnet ef database update` komutu
- Migration SQL script'i uretip DBA onayindan sonra calistirma (`dotnet ef migrations script`)
- Flyway / DbUp gibi migration araclari

---

### S: Filtered index nedir? Neden kullandiniz?

```csharp
entity.HasIndex(e => new { e.IsPublished, e.CreatedAt })
      .HasFilter("[IsPublished] = 0");
```

Normal index tum satirlar icin entry tutar. Filtered index sadece kosulu saglayan satirlar icin entry olusturur. OutboxPublisherService sadece `IsPublished = false` kayitlari sorgular. Zamanla tablo buyudukce islenmis (true) kayitlar index'te yer kaplamaz — index kucuk ve hizli kalir.

---

### S: Flags enum nedir? Neden NotificationChannel icin kullandiniz?

```csharp
[Flags]
public enum NotificationChannel { Email = 1, Sms = 2, Push = 4 }
```

Kullanici birden fazla kanal secebilir (Email + Push). `[Flags]` attribute'u ile bitwise OR islemi yapilir: `Email | Push = 1 | 4 = 5`. DB'de tek bir integer kolonu yeterli — ayri bir many-to-many tablo gerekmez.

**Takip: "Neden 1, 2, 4 degerleri? 1, 2, 3 olmaz mi?"**

Bitwise islem 2'nin kuvvetlerini gerektirir. 3 (`011`) kullanilsa Email (1, `001`) + Sms (2, `010`) kombinasyonu da 3 olur — ayirt edilemez. 2'nin kuvvetleri her bitin bagimsiz bir kanali temsil etmesini saglar.

---

## 5. Validation

### S: Neden FluentValidation tercih ettiniz? Data Annotations veya manuel validasyon da olabilirdi.

**Data Annotations sorunlari:**
- Entity ve DTO'lara attribute eklemek, modeli sorumluluk disina iter
- Karmasik kurallar (orn. "symbol desteklenen listede mi?") icin custom attribute yazmak gerekir
- Error code atamak zor

**Manuel validasyon sorunlari:**
- Controller'da if/else bloklari buyur, okunurluk duser
- Validasyon logici controller'a yapismis olur (SRP ihlali)
- Tekrar kullanim zor

**FluentValidation avantajlari:**
- Deklaratif kural tanimlama: `RuleFor(x => x.Symbol).NotEmpty().Must(...)`
- Error code destegi: `.WithErrorCode("invalid-symbol")` → controller'da error code'a gore 422 vs 400 ayrimi
- Validator sinifi ayri dosyada (SRP)
- `AddValidatorsFromAssemblyContaining<Program>()` ile otomatik DI registration
- Test edilmesi kolay: `new CreateAlarmRequestValidator().TestValidate(request)`

---

### S: Validation neden Controller'da yapiliyor, MVC pipeline'da otomatik yapilamaz mi?

MVC pipeline'da `[ApiController]` attribute'u ile model state validation otomatik calisir ama:
- Bu sadece Data Annotations icin gecerli
- FluentValidation'i pipeline'a entegre etmek icin `FluentValidation.AspNetCore` paketi gerekir
- O paket deprecated oldu, resmi oneri: controller'da manuel `ValidateAsync` cagirmak
- Manuel cagri, error code'a gore farkli HTTP status (422 vs 400) donme esnekligi saglar

---

## 6. Pagination

### S: Neden pagination eklediniz?

Alarm ve bildirim log sayisi arttikca tum kayitlari tek seferde donmek:
- Yuksek memory tuketimi (server + client)
- Yavas response suresi
- Agir DB sorgusu (full table scan)

Pagination ile:
- `CountAsync()` + `Skip/Take` ile verimli veritabani sorgusu
- Client istdigi sayfayi belirler (`page=1&pageSize=20`)
- `TotalCount` ve `TotalPages` ile client toplam kayit sayisini bilir
- Default degerler: page=1, pageSize=20

**Takip: "Cursor-based pagination neden kullanmadiniz?"**

Offset-based pagination bu case icin yeterli:
- Veri seti cok buyuk degil
- Kullanici kendi alarmlarini listeliyor (sinirsiz buyume yok)
- Uygulamasi daha basit

Cursor-based pagination (orn. `createdAt > lastSeen`), milyonlarca kayit ve surekli ekleme olan senaryolarda daha verimli. Ama ek karmasiklik ekler (opaque cursor, bidirectional navigation zorlusu).

---

## 7. RabbitMQ ve MassTransit

### S: MassTransit consumer'larinda retry ve error handling nasil calisiyor?

MassTransit default olarak:
- Basarisiz mesajlari `_error` queue'ya tasinir
- Retry policy tanimlanabilir (exponential backoff, fixed delay, vb.)
- `_skipped` queue ile tuketen consumer olmayan mesajlar ayrilir

Kodda ek retry policy tanimlanmamistir — basit case icin default davranis yeterli. Produksiyonda:
```csharp
cfg.UseMessageRetry(r => r.Intervals(1000, 5000, 15000)); // 3 retry, artan aralik
```

---

### S: Connection ve Channel yonetimi MassTransit ile nasil degisti?

Onceki (raw RabbitMQ.Client):
- `IConnection` singleton olarak DI'ya register edilir
- Her BackgroundService kendi `IChannel`'ini olusturur
- Exchange declare, queue declare, bind, consumer setup hepsi manuel

Simdi (MassTransit):
- Connection/channel yonetimi MassTransit tarafindan otomatik yapilir
- DI'ya `AddMassTransit(x => { ... })` ile register edilir
- `ConfigureEndpoints(context)` ile tum consumer'lar otomatik configure edilir
- Exchange ve queue isimleri convention-based (mesaj tipi adi)

---

## 8. API Tasarimi

### S: Neden PUT yerine PATCH kullandiniz?

- **PUT**: Kaynagin tamami guncellenir (tum alanlari gondermek zorunlu)
- **PATCH**: Kaynagin bir kismi guncellenir

Alarm guncelleme sadece `NotificationChannels` alanini degistiriyor. PUT kullansaydik istemcinin tum alarm alanlarini (Symbol, TargetPrice, AlarmType...) gondermesi gerekirdi — gereksiz veri transferi ve hata riski.

---

### S: DELETE neden her zaman 204 donuyor, kayit yoksa 404 donmuyor mu?

BtcTurk Developer Handbook'ta DELETE endpoint'lerinin idempotent olmasi gerektigi belirtilmis. Ayni DELETE istegi iki kez gonderildiginde:
- 1. cagri: Siler, 204 doner
- 2. cagri: Kayit yok, yine 204 doner

404 donseydi istemci "bir sorun mu var?" diye dusunebilirdi. Idempotent tasarimda sonuc hep ayni: "bu kaynak artik yok" = 204.

---

### S: Neden authentication yok?

Case gereksiniminde acikca "Authentication olmayacak, UserId request'ten alinacak" belirtilmis. Eger eklenecek olsaydi:
- JWT Bearer token ile authentication
- Token'dan UserId claim olarak alinir
- Authorization policy ile kullanici sadece kendi alarmlarini gorebilir
- Middleware seviyesinde uygulanir

---

## 9. Hata Yonetimi

### S: GlobalExceptionHandler ne yapar? Neden try-catch yerine bunu tercih ettiniz?

`IExceptionHandler` (.NET 8+) tum yakalanmamis exception'lari tek noktada yakalar. Avantajlari:
- Controller'larda try-catch tekrarini onler (DRY)
- Tutarli hata formati (`ProblemDetails` — RFC 7807, `type` alani ile kategorize edilmis)
- Loglama tek noktada yapilir
- Exception detaylari disariya sizdirilmaz (guvenlik)

**Takip: "ProblemDetails Type alani ne ise yarar?"**

`type` alani hata kategorisini belirtir. Client bu alana gore hata tipini belirleyebilir:
- `invalid-symbol` → sembol gecersiz, kullaniciya uyari goster
- `invalid-request` → genel validasyon hatasi
- `alarm-already-triggered` → tetiklenmis alarm guncellenemez
- RFC 9110 URL → sunucu hatasi

---

## 10. Concurrency ve Distributed Systems

### S: Multi-instance senaryoda hangi sorunlar olabilir ve nasil cozuldu?

| Sorun | Cozum |
|-------|-------|
| Ayni alarm iki instance tarafindan tetiklenir | RowVersion (optimistic concurrency) |
| Ayni outbox mesaji iki instance tarafindan publish edilir | Redis distributed lock |
| Ayni bildirim mesaji iki kez islenir | Inbox pattern (MessageId deduplikasyon) |

Bu uc mekanizma birlikte calisarak end-to-end veri tutarliligi saglar.

---

## 11. Olceklenebilirlik

### S: Bu sistem 1 milyon alarm icin calismaya devam eder mi?

Dar bogazlar ve cozumleri:

**1. AlarmCheckerConsumer — sembol bazli tum aktif alarmlari cekiyor:**
Sembol bazli index yoksa full table scan olur. Cozum:
- `(Symbol, IsTriggered)` composite index ekle
- `IsTriggered = false` filtered index ile sadece aktif alarmlari indexle

**2. Tek consumer:**
Fiyat mesajlari birikiyor. Cozum:
- MassTransit ile competing consumers: Ayni kuyruktan birden fazla consumer okur
- `ConcurrentMessageLimit` ayarla

**3. OutboxPublisherService polling:**
Batch 50 ile 1 saniye aralik. Yuksek volume'de yeterli olmayabilir. Cozum:
- Batch size artir
- Bos donus yoksa aralik vermeden devam et, bos donuste backoff

---

### S: "AlarmCheckerConsumer'da `ToListAsync()` + `foreach` ile ilgili sembolun tum aktif alarmlarini cekmissiniz. Bu dogru mu? Daha iyi yapilamaz miydi?"

Bu elestiri hakli. Mevcut implementasyon case hacmi icin yeterli olsa da yuksek hacimde ideal degil.

**Problem nerede?**
- Sorun `foreach` kelimesinin kendisi degil
- Sorun, cok fazla satirin uygulama memory'sine cekilmesi ve EF tarafinda track edilmesi
- Ornegin BTC icin yuz binlerce aktif alarm varsa, her fiyat update'inde bunlarin hepsi okunur

**Daha iyi kisa vadeli cozum:**
Tum aktif alarmlari cekmek yerine sadece bu fiyat hareketinde **esigi gecme ihtimali olan** alarmlari sorgulamak.

Ornek:
- Eski fiyat `95_000`, yeni fiyat `96_000`
- `Above` alarm icin sadece `95_000 < TargetPrice <= 96_000` araligindaki kayitlar tetiklenebilir
- `94_000` target'i zaten daha once asilmis olurdu
- `97_000` target'ina ise henuz ulasilmadi

Benzer sekilde:
- `Below` icin `newPrice <= TargetPrice < oldPrice`

Bu yaklasimla:
- Uygulamaya gereksiz satir cekilmez
- Sorgu daha secici olur
- `(Symbol, AlarmType, TargetPrice)` + `IsTriggered = 0` filtered index ise yarar

**Bir adim daha ileri cozum:**
- SQL tarafinda set-based update (`UPDATE ... OUTPUT`) ile tetiklenen alarmlari tek seferde islemek
- Cok yuksek hacimde Redis Sorted Set gibi threshold-friendly veri yapilarina gecmek

**Mulakatta verilebilecek durust cevap:**

"Bu haliyle calisir ama milyonlarca aktif alarm senaryosunda ilk refactor edecegim yer burasi olurdu. Ilk adimim, tum aktif alarmlari cekmek yerine sadece oldPrice ile newPrice arasinda crossing yapan alarmlari DB'de filtrelemek olurdu."

---

## 12. Test Stratejisi

### S: Bu projeyi nasil test ederdiniz?

**Unit testler:**
- Validator kurallari: `new CreateAlarmRequestValidator().TestValidate(request)`
- `GetIndividualChannels`: Flags enum parsing
- `AlarmType` kontrol logicu (`Above`/`Below` threshold karsilastirmasi)

**Integration testler:**
- `WebApplicationFactory` ile in-memory test server
- Test DB (Testcontainers ile gercek SQL Server veya `UseInMemoryDatabase`)
- Alarm CRUD endpoint'leri: Create -> Get -> Patch -> Delete flow
- Tetikleme flow: Alarm olustur -> fiyat publish -> alarm tetiklendi mi kontrol -> notification log olusmus mu
- MassTransit `InMemoryTestHarness` ile consumer testleri

**Outbox/Inbox testleri:**
- Alarm tetiklendiginde OutboxMessage kaydinin DB'de olustigunu dogrula
- OutboxPublisherService'in mesaji MassTransit'e publish ettigini dogrula
- Ayni MessageId ile iki mesaj gonderildiginde tek NotificationLog olusturuldugunu dogrula

---

## 13. Guvenlik

### S: Bu sistemde guvenlik riskleri nelerdir?

| Risk | Aciklama | Cozum |
|------|----------|-------|
| Authentication yok | Herkes herhangi bir UserId ile islem yapabilir | JWT/OAuth2 |
| SQL Injection | EF Core parametreli sorgu kullanir, risk dusuk | Zaten korunuyor |
| Mass assignment | Request model'de sadece gerekli alanlar var | Zaten korunuyor |
| Rate limiting yok | API'ye sinirsiz istek gonderilebilir | AspNetCoreRateLimit veya built-in rate limiter |
| HTTPS yok | Docker ortaminda HTTP | Produksiyonda TLS termination (reverse proxy) |
| Connection string | docker-compose.yml'de acik metin | Kubernetes secrets, Azure Key Vault |

---

## 14. Docker ve Altyapi

### S: Healthcheck neden onemli?

docker-compose.yml'de MSSQL ve RabbitMQ icin healthcheck tanimli. API servisi `depends_on: condition: service_healthy` ile baslatiyor. Bu sayede:
- API, DB hazir olmadan baslamaya calismaz
- Connection refused hatalari onlenir
- `Database.Migrate()` cagrisinda DB'nin hazir oldugundan emin olunur

---

## 15. Ozel Tasarim Tercihleri

### S: Neden `var` yerine explicit type kullaniyorsunuz?

BtcTurk Developer Handbook'ta `var` yerine explicit type kullanimi zorunlu tutulmus.

### S: Neden sembol listesi (BTC, ETH, SOL) hard-coded?

Case gereksinimlerinde sabit bir sembol listesi istenmis. Produksiyonda DB'de `Symbols` tablosu veya dis API'den sembol listesi cekilebilir.

---

## 16. .NET Spesifik Sorular

### S: BackgroundService ile IHostedService arasindaki fark nedir?

- `IHostedService`: `StartAsync` ve `StopAsync` metotlari olan interface
- `BackgroundService`: `IHostedService`'i implement eden abstract class, `ExecuteAsync` ile uzun sureli calisma icin tasarlanmis

### S: MassTransit consumer'lari neden IServiceScopeFactory kullanmiyor?

MassTransit her mesaj icin otomatik DI scope olusturur. Consumer class'i scope icinde resolve edilir, scope bitince dispose olur. Bu nedenle `IServiceScopeFactory` gereksiz — DbContext dogrudan constructor'dan inject edilir.

### S: `JsonStringEnumConverter` neden eklenmis?

Enum degerleri varsayilan olarak integer olarak serialize/deserialize edilir. `JsonStringEnumConverter` ile JSON'da `"Above"` yerine `1` gelmez — Swagger UI ve API istemcilerinde okunurlugu arttirir.

---

## 17. Potansiyel Iyilestirmeler

1. **Retry policy ile Polly**: MassTransit retry policy + circuit breaker
2. **Structured logging (Serilog)**: JSON formatta log, Elasticsearch/Kibana ile arama
3. **API rate limiting**: Kotu niyetli veya hatali istemcilere karsi koruma
4. **Caching**: Aktif alarmlari Redis'te cache'leyerek DB yukunu azaltma
5. **WebSocket/SignalR**: Fiyat degisikliklerini istemciye gercek zamanli push
6. **Dead letter queue**: Islenemeyen mesajlar icin DLQ + alert mekanizmasi
7. **Metrics (Prometheus + Grafana)**: Alarm tetiklenme suresi, mesaj islenme suresi, kuyruk boyutu
8. **MassTransit Saga**: Karmasik workflow'lar icin state machine
9. **Idempotency key (API)**: Ayni POST isteginin duplike alarm olusturmasini onleme
10. **Health checks**: `/health` endpoint ile SQL Server + RabbitMQ + Redis saglik kontrolu

---

## 18. Olasi Canli Kodlama / Whiteboard Sorulari

- "Bu sisteme yeni bir bildirim kanali (orn. Telegram) ekleyin" → `NotificationChannel` enum'a yeni deger ekle, `SendMockNotification`'a yeni case ekle
- "Alarmin belli bir sure sonra otomatik expire olmasini saglayin" → `ExpiresAt` alani + scheduled job veya TTL check in AlarmCheckerConsumer
- "Ayni kullanicinin ayni sembol/fiyat/tip icin duplike alarm olusturmasini engelleyin" → Unique constraint veya controller'da DB kontrolu
- "Bildirim basarisiz olursa yeniden deneme mekanizmasi ekleyin" → MassTransit retry policy veya ayri retry kuyrugu
- "Fiyat gecmisini saklayin ve trend gosterin" → `PriceHistory` tablosu + time-series sorgu veya InfluxDB/TimescaleDB
