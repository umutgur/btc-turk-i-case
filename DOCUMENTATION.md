# Kripto Fiyat Alarm Sistemi - Detayli Dokumantasyon

## Icindekiler

1. [Proje Yapisi](#proje-yapisi)
2. [Mimari Kararlar](#mimari-kararlar)
3. [Veritabani Tasarimi](#veritabani-tasarimi)
4. [API Tasarimi](#api-tasarimi)
5. [Background Servisler](#background-servisler)
6. [MassTransit Topolojisi](#masstransit-topolojisi)
7. [Hata Yonetimi](#hata-yonetimi)
8. [BtcTurk Developer Handbook Uyumlulugu](#btcturk-developer-handbook-uyumlulugu)

---

## Proje Yapisi

```
CryptoPriceAlarm/
├── CryptoPriceAlarm.slnx                    # Solution dosyasi
├── docker-compose.yml                        # Docker compose (API + MSSQL + RabbitMQ + Redis)
├── README.md                                 # Calistirma kilavuzu
├── DOCUMENTATION.md                          # Bu dosya
├── INTERVIEW_PREP.md                         # Mulakat hazirlik dokumani
└── src/
    └── CryptoPriceAlarm.Api/
        ├── Dockerfile                        # Docker imaji
        ├── Program.cs                        # Uygulama giris noktasi
        ├── appsettings.json                  # Yapilandirma
        ├── BackgroundServices/
        │   ├── PriceStore.cs                 # Redis-backed fiyat deposu
        │   ├── PriceGeneratorService.cs      # Rastgele fiyat uretici + MassTransit publisher
        │   ├── AlarmCheckerConsumer.cs       # MassTransit consumer: PriceUpdated -> alarm tetikleme + outbox yazma
        │   ├── OutboxPublisherService.cs     # Outbox tablosunu poll edip MassTransit'e publish (Redis distributed lock)
        │   └── NotificationConsumer.cs       # MassTransit consumer: AlarmTriggered -> inbox deduplikasyon + mock HTTP + MSSQL log
        ├── Data/
        │   └── AlarmDbContext.cs             # EF Core DbContext
        ├── Entities/
        │   ├── Alarm.cs                      # Alarm entity (RowVersion ile optimistic concurrency)
        │   ├── AlarmType.cs                  # Above/Below enum
        │   ├── NotificationChannel.cs        # Email/Sms/Push flags enum
        │   ├── NotificationLog.cs            # Bildirim log entity
        │   ├── OutboxMessage.cs              # Outbox pattern entity
        │   └── InboxMessage.cs               # Inbox pattern entity (idempotency)
        ├── Messages/
        │   ├── PriceUpdated.cs               # Fiyat guncelleme event modeli
        │   └── AlarmTriggered.cs             # Alarm tetiklenme event modeli
        ├── Middleware/
        │   └── GlobalExceptionHandler.cs     # Global hata yakalayici (ProblemDetails Type alani ile)
        ├── Migrations/
        │   ├── *_InitialCreate.cs            # SQL Server migration
        │   ├── *_AddOutboxInbox.cs           # Outbox/Inbox tablolari migration
        │   └── *_AddAlarmRowVersionAndCleanOutbox.cs  # RowVersion + OutboxMessage column drop
        └── V1/
            ├── Controllers/
            │   ├── AlarmsV1Controller.cs     # Alarm CRUD (FluentValidation + AsNoTracking + Pagination)
            │   ├── NotificationLogsV1Controller.cs  # Bildirim log sorgulama (AsNoTracking + Pagination)
            │   └── PricesV1Controller.cs     # Anlik fiyat sorgulama
            ├── Models/
            │   ├── Requests/
            │   │   ├── CreateAlarmRequest.cs
            │   │   ├── PatchAlarmRequest.cs
            │   │   ├── QueryAlarmsRequest.cs       # Page/PageSize parametreleri ile
            │   │   └── QueryNotificationLogsRequest.cs  # Page/PageSize parametreleri ile
            │   └── Responses/
            │       ├── CreateAlarmResponse.cs
            │       ├── GetAlarmResponse.cs
            │       ├── PaginatedResponse.cs        # Generic sayfalama response
            │       ├── PatchAlarmResponse.cs
            │       ├── QueryAlarmsResponse.cs
            │       ├── QueryNotificationLogsResponse.cs
            │       └── QueryPricesResponse.cs
            └── Validators/
                ├── CreateAlarmRequestValidator.cs   # FluentValidation: UserId, Symbol, TargetPrice, Channels
                └── PatchAlarmRequestValidator.cs    # FluentValidation: Channels
```

---

## Mimari Kararlar

### Repository Layer Yok

BtcTurk Developer Handbook'ta acikca belirtildigi gibi, Entity Framework Core zaten CRUD ve sorgu yetenekleri saglamaktadir. Ek bir repository katmani gereksiz soyutlama ekler. Controller'lar dogrudan `AlarmDbContext` uzerinden veritabanina erismektedir.

### Service Layer Yok

Handbook'a uygun olarak, controller'lar dogrudan veri erisim katmanina (DbContext) erismektedir. Bu yaklasim:
- Her request icin kod yurutmeyi azaltir
- Gereksiz soyutlamayi onler
- Unit test'i kolaylastirir

### Basit ve Anlasilir Mimari

Case'de belirtildigi gibi "Mimari olabildigince basit ve anlasilir tutulmali, gereksiz pattern veya karmasik mimarilerden kacinilmalidir." Bu nedenle:
- CQRS, MediatR gibi pattern'ler kullanilmamistir
- Dogrudan Controller -> DbContext erisimi tercih edilmistir
- Background service'ler standart `IHostedService` altyapisi ile implement edilmistir

### Event-Driven Mimari (MassTransit + RabbitMQ) + Outbox/Inbox Pattern

Fiyat degisiklikleri ve bildirim gonderimleri MassTransit uzerinden (RabbitMQ transport) asenkron olarak islenmektedir:
- **PriceGeneratorService** fiyat guncellemelerini `PriceUpdated` event'i olarak publish eder
- **AlarmCheckerConsumer** bu event'leri consume ederek alarm kontrolu yapar, tetiklenen alarmlar icin **OutboxMessage** kaydini DB'ye yazar (alarm state ile ayni transaction'da). RowVersion ile optimistic concurrency korunur.
- **OutboxPublisherService** OutboxMessages tablosunu 1 saniyelik aralikla poll eder ve bekleyen mesajlari MassTransit'e publish eder. Redis distributed lock ile multi-instance ortamda tek publisher calisir.
- **NotificationConsumer** bildirim mesajlarini consume eder, **InboxMessage** tablosuyla deduplikasyon kontrolu yapar, mock HTTP istegi simule eder ve MSSQL'e log yazar

**Outbox Pattern** ile DB yazma ve mesaj publish ayni transaction'da garanti edilir. `SaveChangesAsync()` basarisiz olursa mesaj kuyruga gitmez — veri tutarliligi korunur.

**Inbox Pattern** ile consumer tarafinda idempotency saglanir. Ayni mesaj tekrar teslim edilse bile `MessageId` uzerinden tespit edilerek tekrar islenmez.

Bu yaklasim polling yerine event-driven mimari saglar, servisleri birbirinden bagimsizlastirir ve at-least-once delivery garantisi ile veri tutarliligini korur.

### MassTransit vs RabbitMQ.Client

MassTransit, ham RabbitMQ.Client yerine tercih edilmistir:
- **Consumer lifecycle yonetimi**: DI scope olusturma, retry, error queue otomatik
- **Typed messaging**: Strongly-typed mesaj modelleri, serialize/deserialize otomatik
- **Exchange/Queue convention**: Mesaj tipine gore otomatik topoloji olusturma
- **Concurrency control**: Prefetch count, concurrent message limit otomatik yonetim
- **Testability**: InMemory transport ile kolay test

### MSSQL ile Kalici Veri Depolama

InMemory veritabani yerine SQL Server kullanilarak veriler kalici hale getirilmistir. EF Core migration'lari ile schema yonetimi saglanmaktadir. Uygulama baslatildiginda `Database.Migrate()` cagrilarak migration'lar otomatik uygulanir.

### Redis ile Fiyat Depolama ve Distributed Lock

PriceStore, fiyat bilgilerini Redis Hash yapisinda (`crypto:prices` key'i) saklar. `StackExchange.Redis` kutuphanesi ile `IConnectionMultiplexer` singleton olarak register edilmistir. Ayrica OutboxPublisherService, Redis uzerinde distributed lock kullanarak multi-instance ortamda tek publisher'in calismasini garanti eder.

### FluentValidation

Controller'lardaki manuel if/else validasyon bloklari yerine FluentValidation kullanilmistir:
- Validasyon kurallari ayri validator siniflarinda tanimlanir (SRP)
- Hata mesajlari ve error code'lar deklaratif olarak belirlenir
- `AddValidatorsFromAssemblyContaining<Program>()` ile tum validator'lar otomatik register edilir

### Pagination

Liste endpoint'leri (`QueryAlarms`, `QueryNotificationLogs`) `PaginatedResponse<T>` ile sayfalamali sonuc doner:
- `Page` ve `PageSize` parametreleri ile kontrol edilir (default: page=1, pageSize=20)
- `TotalCount` ve `TotalPages` meta bilgileri icerir
- `CountAsync()` + `Skip/Take` ile verimli veritabani sorgulari

---

## Veritabani Tasarimi

### Alarm Tablosu

| Alan | Tip | Aciklama |
|------|-----|----------|
| Id | long | Primary key, auto-increment |
| UserId | long | Kullanici kimlik numarasi |
| Symbol | string(10) | Kripto para sembol (BTC, ETH, SOL) |
| TargetPrice | decimal(18,8) | Hedef fiyat |
| AlarmType | enum | Above (1) veya Below (2) |
| NotificationChannels | flags enum | Email (1), Sms (2), Push (4) - birden fazla secim icin flags |
| IsTriggered | bool | Alarm tetiklendi mi? |
| TriggeredPrice | decimal? | Tetiklenme anindaki fiyat |
| TriggeredAt | DateTime? | Tetiklenme zamani |
| CreatedAt | DateTime | Olusturulma zamani |
| RowVersion | byte[] | Optimistic concurrency token (SQL Server rowversion) |

### NotificationLog Tablosu

| Alan | Tip | Aciklama |
|------|-----|----------|
| Id | long | Primary key, auto-increment |
| AlarmId | long | Ilgili alarm FK |
| UserId | long | Kullanici kimlik numarasi |
| Symbol | string(10) | Kripto para sembol |
| AlarmType | enum | Alarm tipi |
| Channel | enum | Bildirim kanali (tek) |
| TargetPrice | decimal(18,8) | Hedef fiyat |
| TriggeredPrice | decimal(18,8) | Tetiklenen anlik fiyat |
| TriggeredAt | DateTime | Tetiklenme zamani |
| SentAt | DateTime | Bildirim gonderim zamani |
| IsSuccess | bool | Basarili mi? |

### OutboxMessage Tablosu

| Alan | Tip | Aciklama |
|------|-----|----------|
| Id | long | Primary key, auto-increment |
| MessageBody | string(max) | JSON serialize edilmis mesaj |
| CreatedAt | DateTime | Olusturulma zamani |
| PublishedAt | DateTime? | MassTransit'e publish zamani |
| IsPublished | bool | Publish edildi mi? (filtered index: IsPublished = 0) |

### InboxMessage Tablosu

| Alan | Tip | Aciklama |
|------|-----|----------|
| MessageId | Guid | Primary key — producer tarafindan atanan benzersiz mesaj ID |
| ProcessedAt | DateTime | Isleme zamani |

### NotificationChannel - Flags Enum Kullanimi

Kullanici birden fazla bildirim kanali secebildigi icin `[Flags]` enum kullanildi:

```csharp
[Flags]
public enum NotificationChannel
{
    Email = 1,   // 001
    Sms = 2,     // 010
    Push = 4     // 100
}
```

Ornegin bir kullanici hem Email hem Push secerse deger `5` (001 | 100 = 101) olarak saklanir. Bu yaklasim veritabaninda tek bir alanda birden fazla secimi tutmayi saglar.

---

## API Tasarimi

### RESTful Standartlar

BtcTurk Handbook'taki RESTful endpoint URL semalarina uygun olarak:

| Islem | Method | Endpoint |
|-------|--------|----------|
| List | GET | `/v1/alarms` |
| Single | GET | `/v1/alarms/{id}` |
| Create | POST | `/v1/alarms` |
| Partial Update | PATCH | `/v1/alarms/{id}` |
| Delete | DELETE | `/v1/alarms/{id}` |

### Controller Isimlendirme

Handbook'ta belirtildigi sekilde controller'lar cogul isim ve versiyon ile adlandirildi:

- `AlarmsV1Controller` -> `/v1/alarms`
- `NotificationLogsV1Controller` -> `/v1/notification-logs`
- `PricesV1Controller` -> `/v1/prices`

### Strict Action Naming

Handbook'ta yalnizca 6 action ismine izin verildigi belirtilmistir:

| HTTP Verb | Method Adi | Kullanim |
|-----------|-----------|----------|
| GET (list) | `QueryAlarms` | Alarm listesi (sayfalamali) |
| GET (single) | `GetAlarm` | Tekil alarm |
| POST | `CreateAlarm` | Yeni alarm |
| PATCH | `PatchAlarm` | Bildirim kanali guncelleme |
| DELETE | `DeleteAlarm` | Alarm silme |

### Strict Action Ordering

Controller icindeki action'lar Handbook sirasina uygun dizilmistir:
1. HttpGet ("") - Query
2. HttpGet ("{id}") - Get
3. HttpPost ("") - Create
4. HttpPatch ("{id}") - Patch
5. HttpDelete ("{id}") - Delete

### HTTP Status Kodlari

Handbook kurallarina uygun olarak:
- **Query (GET list)**: Her zaman 200 doner, bos sonuc icin bos array
- **Create (POST)**: 201 Created doner
- **Get (GET single)**: 200 veya 404
- **Patch**: 200, 404 veya 400
- **Delete**: Her zaman 204 doner (idempotent, 404 donmez)

### ProblemDetails Type Alani

Hata response'larinda `type` alani ile hata kategorisi belirtilir:
- **500**: `https://tools.ietf.org/html/rfc9110#section-15.6.1`
- **422** (gecersiz sembol): `invalid-symbol`
- **400** (gecersiz request): `invalid-request`
- **400** (tetiklenmis alarm guncelleme): `alarm-already-triggered`

### API Versioning

`Asp.Versioning.Mvc` paketi ile URL-based versioning (`/v1/...`) kullanilmaktadir.

---

## Background Servisler

### PriceStore

Redis-backed fiyat deposu. `StackExchange.Redis` kutuphanesi ile Redis Hash (`crypto:prices` key'i) kullanarak fiyat bilgilerini saklar. Singleton olarak register edilmistir, boylece `PricesV1Controller` anlik fiyatlara erisebilir. Redis kullanimi sayesinde uygulama restart'inda fiyat verisi kaybolmaz ve birden fazla API instance'i ayni fiyat verisini gorur.

### PriceGeneratorService

- Her 5 saniyede bir BTC, ETH ve SOL icin rastgele fiyat degisimi uretir
- Degisim orani: -%2 ile +%2 arasi (realistic fiyat hareketi simule eder)
- Baslangic fiyatlari: BTC=95000, ETH=3200, SOL=180
- Fiyat hem `PriceStore`'a yazilir (API icin) hem MassTransit ile `PriceUpdated` event'i olarak publish edilir
- `BackgroundService` sinifini miras alir

### AlarmCheckerConsumer (MassTransit Consumer + Outbox Producer)

- MassTransit `IConsumer<PriceUpdated>` implementasyonu
- Gelen fiyat icin ilgili sembolun aktif (tetiklenmemis) alarmlarini MSSQL'den kontrol eder
- Alarm kosulunu degerlendirir:
  - **Above**: Guncel fiyat >= Hedef fiyat
  - **Below**: Guncel fiyat <= Hedef fiyat
- Tetiklenen alarm icin:
  1. Alarm'i triggered olarak isaretler
  2. Her bildirim kanali icin `Guid.NewGuid()` ile benzersiz `MessageId` atar
  3. `OutboxMessage` kaydini DB'ye ekler (dogrudan MassTransit publish yapmaz)
  4. **Per-alarm `SaveChangesAsync()`** ile alarm state + outbox mesajlari commit edilir
  5. `DbUpdateConcurrencyException` catch ile RowVersion cakismasi handle edilir (baska instance zaten tetiklemis)
- MassTransit scope'lu DbContext saglar, `IServiceScopeFactory` gerekmez

### OutboxPublisherService (Redis Distributed Lock ile)

- 1 saniye aralikla `OutboxMessages` tablosunu poll eder (`IsPublished = false`, `OrderBy CreatedAt`, batch 50)
- **Redis distributed lock** ile multi-instance ortamda tek publisher calisir:
  - `StringSetAsync(lockKey, lockValue, ttl, When.NotExists)` ile lock alinir
  - Lock key: `outbox-publisher-lock`, TTL: 30 saniye
  - Islem bitince Lua script ile compare-and-delete (sadece kendi lock'unu siler)
  - Lock alinamazsa cycle atlanir, 1 saniye sonra tekrar denir
- Mesaji JSON'dan `AlarmTriggered` tipine deserialize edip MassTransit ile typed publish yapar
- Basarili publish sonrasi `IsPublished = true` ve `PublishedAt` gunceller, batch sonunda `SaveChangesAsync()`
- At-least-once delivery garantisi saglar (publish basarili + SaveChanges basarisiz = tekrar publish, inbox halleder)

### NotificationConsumer (MassTransit Consumer + Inbox)

- MassTransit `IConsumer<AlarmTriggered>` implementasyonu
- **Inbox deduplikasyon kontrolu**: `InboxMessages` tablosundan `MessageId` ile kontrol yapar, zaten islenmis mesajlari atlar
- Her bildirim kanali icin mock HTTP istegi simule eder (loglama)
- `NotificationLog` + `InboxMessage` kaydini **ayni `SaveChangesAsync()`** ile atomik olarak yazar
- `DbUpdateException` catch ile PK constraint violation'i (race condition) graceful handle eder
- MassTransit scope'lu DbContext saglar, `IServiceScopeFactory` gerekmez

---

## MassTransit Topolojisi

MassTransit, RabbitMQ exchange ve queue yapilandirmasini convention-based olarak otomatik yonetir:

```
Exchange: CryptoPriceAlarm.Api.Messages:PriceUpdated
  └── Queue: alarm-checker-consumer
        └── Consumer: AlarmCheckerConsumer

Exchange: CryptoPriceAlarm.Api.Messages:AlarmTriggered
  └── Queue: notification-consumer
        └── Consumer: NotificationConsumer
```

### Mesaj Modelleri

**PriceUpdated**: Fiyat guncelleme event'i
- `Symbol`: Kripto para sembol (BTC, ETH, SOL)
- `Price`: Guncel fiyat
- `Timestamp`: Guncelleme zamani

**AlarmTriggered**: Alarm tetiklenme event'i
- `MessageId`: Benzersiz mesaj ID (Guid — inbox deduplikasyonu icin)
- `AlarmId`: Tetiklenen alarm ID
- `UserId`: Kullanici ID
- `Symbol`: Kripto para sembol
- `AlarmType`: Above/Below
- `Channel`: Email/Sms/Push
- `TargetPrice`: Hedef fiyat
- `TriggeredPrice`: Tetiklenme fiyati
- `TriggeredAt`: Tetiklenme zamani

---

## Hata Yonetimi

### Global Exception Handler

Handbook'ta belirtildigi gibi `try-catch` bloklari yerine global exception handler kullanilmistir:

```csharp
public class GlobalExceptionHandler : IExceptionHandler
```

- `IExceptionHandler` interface'ini implement eder (.NET 8+ pattern)
- Tum yakalanmamis exception'lari loglar
- Kullaniciya `ProblemDetails` formatiyla hata doner (`type` alani ile kategorize edilmis)
- Detayli hata bilgisi disariya sizdirilmaz

### Validasyon (FluentValidation)

Controller seviyesinde FluentValidation ile validasyonlar yapilmaktadir:
- `CreateAlarmRequestValidator`: UserId > 0, Symbol desteklenmis mi, TargetPrice > 0, en az bir kanal
- `PatchAlarmRequestValidator`: En az bir kanal secilmis mi
- Hata durumunda error code'a gore 422 (invalid-symbol) veya 400 donulur

---

## BtcTurk Developer Handbook Uyumlulugu

| Kural | Durum | Aciklama |
|-------|-------|----------|
| Repository layer kullanma | Uygulandı | Controller -> DbContext dogrudan erisim |
| Service layer kullanma | Uygulandı | Gereksiz soyutlama eklenmedi |
| Caching soyutlamasi kullanma | Uygulandı | Redis dogrudan kullanildi, ek soyutlama eklenmedi |
| Logger soyutlamasi kullanma | Uygulandı | `Microsoft.Extensions.Logging` dogrudan |
| Cogul controller isimleri | Uygulandı | Alarms, Prices, NotificationLogs |
| 6 strict action ismi | Uygulandı | Query, Create, Get, Patch, Delete |
| Action siralama | Uygulandı | Query, Get, Post, Patch, Delete |
| Explicit type kullanimi | Uygulandı | `var` yerine acik tip kullanimi |
| Global exception handler | Uygulandı | `IExceptionHandler` implementasyonu |
| PascalCase sinif/metod | Uygulandı | Tum sinif ve metod isimleri PascalCase |
| camelCase + _ prefix private | Uygulandı | `_dbContext`, `_logger`, `_priceStore` |
| Yorum kurallari | Uygulandı | Minimal yorum, gereksiz yorum eklenmedi |
| DELETE icin 404 donme | Uygulandı | Her zaman 204 doner |
| Query icin 404 donme | Uygulandı | Bos array doner |
| RESTful URL semasi | Uygulandı | `/v1/[resource-name]/{id}` |
| AsNoTracking GET endpoint'ler | Uygulandı | QueryAlarms, GetAlarm, QueryNotificationLogs |
| ProblemDetails Type alani | Uygulandı | Hata kategorileri Type ile belirtilir |
| FluentValidation | Uygulandı | Deklaratif validasyon kurallari |
| Pagination | Uygulandı | PaginatedResponse ile sayfalamali sonuclar |
| Optimistic concurrency | Uygulandı | RowVersion ile alarm tetikleme koruması |
| Distributed lock | Uygulandı | Redis lock ile OutboxPublisher koruması |

---

## Calisma Akisi

```
[PriceGeneratorService]
    |
    |---(5sn araliklarla)---> [PriceStore -> Redis] (API icin fiyat guncelle)
    |
    |---(MassTransit publish)---> [PriceUpdated event]
                                    |
                                    v
                          [AlarmCheckerConsumer] (MassTransit consumer)
                                    |
                                    v
                          Aktif alarmlar MSSQL'den cekilir
                                    |
                                    v
                          Kosul karsilandi mi? (Above/Below)
                                    |
                              [Evet]----> Alarm state + OutboxMessage per-alarm SaveChanges
                                    |         (RowVersion ile concurrency korunmasi)
                                    |           |
                                    |           v
                                    |     [OutboxPublisherService] (1sn poll, Redis distributed lock)
                                    |           |
                                    |           v
                                    |     OutboxMessage okunur, AlarmTriggered olarak MassTransit'e publish edilir
                                    |           |
                                    |           v
                                    |     [NotificationConsumer] (MassTransit consumer)
                                    |           |
                                    |           v
                                    |     Inbox kontrolu (MessageId ile deduplikasyon)
                                    |           |
                                    |           v
                                    |     Mock HTTP bildirim + InboxMessage + NotificationLog atomik MSSQL kaydi
                                    |
                              [Hayir]---> Bir sonraki mesaji bekle
```

---

## Case Gereksinimleri Kontrol Listesi

| Gereksinim | Durum |
|-----------|-------|
| Farklı kripto birimler icin birden fazla alarm | Tamamlandi |
| Sistem genelinde sembol listesi | Tamamlandi (BTC, ETH, SOL) |
| Above/Below alarm tipi | Tamamlandi |
| EMAIL, SMS, PUSH bildirim kanallari | Tamamlandi |
| Birden fazla kanal secimi | Tamamlandi (Flags enum) |
| Hayali HTTP istegi ile bildirim | Tamamlandi (mock HTTP) |
| Bildirimler DB'de loglanmasi | Tamamlandi (MSSQL NotificationLog) |
| Log icerisinde gerekli bilgiler | Tamamlandi |
| Yeni alarm ekleme | POST /v1/alarms |
| Aktif alarmlari listeleme | GET /v1/alarms?isTriggered=false |
| Aktif alarmlari silme | DELETE /v1/alarms/{id} |
| Bildirim kanali guncelleme | PATCH /v1/alarms/{id} |
| Tetiklenmis alarmlari listeleme | GET /v1/alarms?isTriggered=true |
| Bildirim loglarini goruntuleme | GET /v1/notification-logs |
| Rastgele fiyat uretimi | PriceGeneratorService |
| Fiyat degisince alarm kontrolu | AlarmCheckerConsumer (event-driven) |
| Guncel .NET versiyonu | .NET 10 |
| Authentication yok, UserId request'ten | Tamamlandi |
| MSSQL veritabani | Tamamlandi (SQL Server + EF Core) |
| MassTransit event-driven mimari | Tamamlandi |
| Outbox pattern (atomik DB + mesaj) | Tamamlandi |
| Inbox pattern (consumer idempotency) | Tamamlandi |
| Redis fiyat deposu | Tamamlandi (StackExchange.Redis) |
| Redis distributed lock | Tamamlandi (OutboxPublisher) |
| Optimistic concurrency (RowVersion) | Tamamlandi (AlarmCheckerConsumer) |
| FluentValidation | Tamamlandi |
| Pagination | Tamamlandi |
| Docker destegi | Tamamlandi (Docker Compose) |
| RESTful API | Tamamlandi |
| Basit mimari | Tamamlandi |
| BtcTurk Developer Handbook referans | Tamamlandi |
