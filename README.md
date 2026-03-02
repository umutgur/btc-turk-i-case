# Kripto Fiyat Alarm Sistemi

BtcTurk Developer Code Case - Kullanicilarin API araciligi ile kripto para biriminde fiyat alarmlari kurabildigi bir sistem.

## Gereksinimler

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Docker](https://www.docker.com/get-started)

## Projeyi Calistirma

### Docker ile (Onerilen)

```bash
docker compose up --build
```

Bu komut asagidaki servisleri ayaga kaldirir:
- **API**: `http://localhost:8080`
- **MSSQL**: `localhost:1433`
- **RabbitMQ AMQP**: `localhost:5672`
- **RabbitMQ Management UI**: `http://localhost:15672` (guest/guest)
- **Redis**: `localhost:6379`

### .NET CLI ile

Oncelikle MSSQL, RabbitMQ ve Redis'in yerel ortamda calistigi dogrulanmalidir.

```bash
cd src/CryptoPriceAlarm.Api
dotnet run
```

API `http://localhost:5062` adresinde calisir.

## Mimari

```
PriceGenerator -> RabbitMQ [price-updates] -> AlarmChecker -> MSSQL [OutboxMessages]
                    |                                              |
                    v                                              v
               PriceStore (Redis)                          OutboxPublisher -> RabbitMQ [alarm-notifications]
           (API icin korunuyor)                                                        |
                                                                                       v
                                                                              NotificationConsumer
                                                                    (Inbox deduplikasyon + Mock HTTP + MSSQL Log)
```

### RabbitMQ Topolojisi

```
Exchange: price-updates (fanout, durable)
  └── Queue: price-updates-alarm-checker (durable)
        └── Consumer: AlarmCheckerService

Exchange: alarm-notifications (fanout, durable)
  └── Queue: alarm-notifications-processor (durable)
        └── Consumer: NotificationConsumerService
```

### Docker Compose Yapisi

```
┌──────────┐     ┌──────────────┐     ┌──────────────────────┐
│  MSSQL   │◄────│  API (8080)  │────►│  RabbitMQ            │
│  (1433)  │     │              │     │  AMQP (5672)         │
└──────────┘     │              │     │  Management (15672)  │
                 │              │     └──────────────────────┘
┌──────────┐     │              │
│  Redis   │◄────│              │
│  (6379)  │     └──────────────┘
└──────────┘
```

## API Endpoints

Tum endpoint'ler `v1` versiyonu ile calismaktadir.

### Semboller

| Method | Endpoint | Aciklama |
|--------|----------|----------|
| GET | `/v1/symbols` | Desteklenen sembolleri ve anlik fiyatlari listeler |

### Alarmlar

| Method | Endpoint | Aciklama |
|--------|----------|----------|
| GET | `/v1/alarms?userId={id}` | Kullanicinin alarmlarini listeler |
| POST | `/v1/alarms` | Yeni alarm olusturur |
| GET | `/v1/alarms/{id}` | Tek bir alarmi getirir |
| PATCH | `/v1/alarms/{id}` | Alarm bildirim kanallarini gunceller |
| DELETE | `/v1/alarms/{id}` | Aktif alarmi siler |

### Bildirim Loglari

| Method | Endpoint | Aciklama |
|--------|----------|----------|
| GET | `/v1/notification-logs?userId={id}` | Bildirim loglarini listeler |

## Ornek Kullanim

### Yeni Alarm Olusturma

```bash
curl -X POST http://localhost:8080/v1/alarms \
  -H "Content-Type: application/json" \
  -d '{
    "userId": 1,
    "symbol": "BTC",
    "targetPrice": 100000,
    "alarmType": "Above",
    "notificationChannels": ["Email", "Push"]
  }'
```

### Aktif Alarmlari Listeleme

```bash
curl "http://localhost:8080/v1/alarms?userId=1&isTriggered=false"
```

### Tetiklenmis Alarmlari Listeleme

```bash
curl "http://localhost:8080/v1/alarms?userId=1&isTriggered=true"
```

### Alarm Bildirim Kanallarini Guncelleme

```bash
curl -X PATCH http://localhost:8080/v1/alarms/1 \
  -H "Content-Type: application/json" \
  -d '{
    "notificationChannels": ["Email", "Sms", "Push"]
  }'
```

### Bildirim Loglarini Goruntuleme

```bash
curl "http://localhost:8080/v1/notification-logs?userId=1&alarmId=1"
```

### Alarm Silme

```bash
curl -X DELETE http://localhost:8080/v1/alarms/1
```

### Anlik Fiyatlari Goruntuleme

```bash
curl http://localhost:8080/v1/symbols
```

## Swagger UI

Uygulama calisirken tarayicinizdan Swagger UI'a erisebilirsiniz:

- **Swagger UI**: `http://localhost:8080` (Docker) veya `http://localhost:5062` (.NET CLI)
- **Swagger JSON**: `http://localhost:8080/swagger/v1/swagger.json`
- **OpenAPI JSON**: `http://localhost:8080/openapi/v1.json`

## Teknolojiler

- .NET 10
- ASP.NET Core Web API
- Entity Framework Core (SQL Server)
- Redis (Distributed Price Cache)
- RabbitMQ (Event-Driven Messaging)
- Swashbuckle (Swagger UI)
- API Versioning
- Docker & Docker Compose
