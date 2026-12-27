# Paymos .NET SDK

[English](README.md) | [简体中文](README.zh-CN.md) | **Русский** | [Español](README.es.md) | [Deutsch](README.de.md) | [Türkçe](README.tr.md)

Официальный клиент на .NET 8+ для Paymos Merchant API, включая статические кошельки для клиентов и ленту подтверждённых депозитов. Работает поверх `HttpClient`, поддерживает `CancellationToken`, ограниченный обход курсоров через `IAsyncEnumerable`, структурированные ошибки, безопасные повторы, HMAC-подпись запросов и проверку подписи вебхуков по сырому телу запроса.

[![Видео: быстрый старт с Paymos API за 10 минут — от песочницы до подписанных вебхуков](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **Видеообзор (1:22, субтитры на 6 языках):** [Смотреть на YouTube](https://www.youtube.com/watch?v=aHQfHszuRBo)

```bash
dotnet add package Paymos
```

```csharp
using Paymos;

using var paymos = new PaymosClient("pk_test_...", "sk_test_...");

// Compatible amount-only call (Products omitted / null; 7-arg positional ctor unchanged)
var invoice = await paymos.Invoices.CreateAsync(new CreateInvoiceRequest(
    ProjectId: "prj_...",
    Amount: "10.00",
    Currency: "USD",
    ExternalOrderId: "order_123"));
```

### Позиции товаров (`products[]`)

Задайте необязательное `init`-свойство `Products` (`1..50` элементов `InvoiceProduct`) в `CreateInvoiceRequest`, чтобы показать состав заказа на странице оплаты, или оставьте `Products` равным `null` для совместимого счёта только с суммой (`amount-only`). Для каждого `InvoiceProduct` обязательны `Title` (не больше 200 скалярных значений Unicode), положительное `int32`-значение `Quantity` и десятичная строка `UnitAmount` (в валюте счёта). Поле `Description` (обычный текст, не больше 2000 скаляров) — необязательное nullable `init`-свойство; если оно `null`, в запрос оно не попадает.

```csharp
// 1-item invoice with optional Description
var singleInvoice = await paymos.Invoices.CreateAsync(new CreateInvoiceRequest(
    ProjectId: "prj_...",
    Amount: "47.00",
    Currency: "USD",
    ExternalOrderId: "order_product_single")
{
    Products =
    [
        new InvoiceProduct
        {
            Title = "Studio Pro",
            Description = "One-month access",
            Quantity = 2,
            UnitAmount = "24.50",
        }
    ]
});

// Multi-item cart including a minimal 3-field item (no Description)
var cartInvoice = await paymos.Invoices.CreateAsync(new CreateInvoiceRequest(
    ProjectId: "prj_...",
    Amount: "59.00",
    Currency: "USD",
    ExternalOrderId: "order_product_multi")
{
    Products =
    [
        new InvoiceProduct
        {
            Title = "Studio Pro",
            Description = "One-month access",
            Quantity = 2,
            UnitAmount = "24.50",
        },
        new InvoiceProduct
        {
            Title = "Priority Support",
            Quantity = 1,
            UnitAmount = "12.00",
        }
    ]
});

foreach (var item in cartInvoice.Order.Products ?? [])
{
    Console.WriteLine($"{item.Title} x{item.Quantity} @ {item.UnitAmount}");
}
```

- **Итоговая сумма берётся из `Amount`:** `Amount` задаёт точную сумму заказа и никогда не пересчитывается из `sum(Quantity * UnitAmount)`.
- **Повтор после первого успешного создания:** первый успешный вызов `CreateAsync` фиксирует `Order.Products` на счёте. Повторный запрос с тем же `ExternalOrderId` и неизменными `(Amount, Currency, Network)` вернёт HTTP 200 с исходными `Invoice` и `Order.Products`, даже если список `Products` поменялся. Если изменить `(Amount, Currency, Network)`, SDK выбросит `PaymosApiException` со статусом `409` (`invoice_idempotency_conflict`). Для старых счетов и счетов `amount-only` возвращается `Order.Products == null`.
- **Вебхуки:** подписанные вебхуки по счетам не содержат поле `products`.

Все методы возвращают строго типизированные record-типы. `ListAsync` отдаёт одну страницу `Page<T>`, а `IterateAsync` предоставляет ограниченный `IAsyncEnumerable<T>`, который сам листает курсоры. При ошибке API выбрасывается `PaymosApiException` — в нём сохраняются HTTP-статус, код проблемы, имя поля, заголовки, тело ответа, категория ошибки и значение `Retry-After`.

### Каталог, курсы и методы оплаты

```csharp
// Публичный каталог активов и сетей — GET /v1/catalog (без API-ключа и HMAC-заголовков)
var catalog = await paymos.Catalog.GetAsync();

// Актуальные курсы — GET /v1/rates (ключ pk_ или rk_)
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// Методы оплаты проекта и PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods (ключ pk_)
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### Выводы, оценка комиссии и идемпотентность

С ключом выплат (`rk_test_...` или `rk_live_...`) проверьте доступные сети, минимумы, комиссии и оценку адреса (`warm`/`cold`) до создания вывода:

```csharp
var options = await paymos.Withdrawals.OptionsAsync();
var estimate = await paymos.Withdrawals.EstimateAsync(new EstimateWithdrawalRequest(
    Currency: "USDT",
    Network: "TRC20",
    DestinationAddress: "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
    Amount: "50.00"));
Console.WriteLine($"{estimate.Fee} ({estimate.DestinationState}), blockers: {estimate.Blockers.Count}");

try
{
    var withdrawal = await paymos.Withdrawals.CreateAsync(new CreateWithdrawalRequest(
        DestinationAddress: "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
        Network: "TRC20",
        Currency: "USDT",
        Amount: "50.00",
        ExternalOrderId: "payout_2026_05_01_001",
        MaxFee: "2.00")); // необязательный потолок комиссии
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// После отправки транзакции элементы списка содержат TxHash и ExplorerUrl
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

Поле `MaxFee` отклонит вывод с кодом `409 withdrawal_fee_exceeded` (`ex.ActualFee`, `ex.MaxFee`), если текущая комиссия сети превысит заданный предел. В `Withdrawals.CreateAsync` при повторе действует строгая проверка параметров: тот же `ExternalOrderId` с прежними параметрами вернёт HTTP `200` и заголовок `Idempotent-Replayed: true`, а изменённые параметры выбросят `PaymosApiException` (`409 withdrawal_idempotency_conflict`) с `ex.ExistingWithdrawalId` и `ex.ConflictingFields` (пустой список по умолчанию для остальных ошибок).

Платёжный канал — набор постоянных адресов для пополнения, закреплённый за одним плательщиком. Создайте канал, прочитайте доступные сети, затем опрашивайте ленту подтверждённых депозитов и сохраняйте курсор:

```csharp
var channel = await paymos.PaymentChannels.CreateAsync(
    new CreatePaymentChannelRequest(ProjectId: "prj_...", ExternalId: "customer_42"));

foreach (var rail in channel.Networks)
{
    if (rail.Address is null) continue; // this rail has not provisioned yet
    Console.WriteLine($"{rail.Network} {rail.Status} {rail.Address}");
}

var feed = await paymos.PaymentChannelDeposits.ReadAsync(
    new PaymentChannelDepositFeedOptions(Cursor: savedCursor, Limit: 100));
foreach (var deposit in feed.Items) await CreditDepositAsync(deposit); // one credit per deposit.Id, see below
await SaveCursorAsync(feed.NextCursor);
```

Лента депозитов и вебхуки по депозитам сообщают об одних и тех же поступлениях, поэтому оба потока должны приходить в один метод `CreditDepositAsync` с дедупликацией по собственному `Id` депозита (`pcd_...`). Пример с SQL-хранилищем (`credited_deposits.deposit_id` — первичный ключ; синтаксис PostgreSQL, Npgsql + Dapper):

```csharp
async Task CreditDepositAsync(PaymentChannelDeposit deposit)
{
    if (!deposit.IsFinal || deposit.ProjectId != MyProjectId || deposit.IsTest != MyIsTest) return;

    await using var tx = await db.BeginTransactionAsync();
    // The insert and the balance update commit together or not at all. A second
    // delivery, a second endpoint's copy, or a re-read feed page inserts nothing.
    var inserted = await db.ExecuteAsync(
        "INSERT INTO credited_deposits (deposit_id, payer, amount) VALUES (@Id, @Payer, @Net::numeric) " +
        "ON CONFLICT (deposit_id) DO NOTHING",
        new { deposit.Id, Payer = deposit.PaymentChannelExternalId, deposit.Net }, tx);
    if (inserted == 1)
    {
        await db.ExecuteAsync(
            "UPDATE balances SET amount = amount + @Net::numeric WHERE payer = @Payer",
            new { deposit.Net, Payer = deposit.PaymentChannelExternalId }, tx);
    }
    await tx.CommitAsync();
}
```

Четыре детали, на которых легко ошибиться, если гадать. Повторный вызов с тем же `ExternalId` возвращает **тот же** канал — код `200` вместо `201`, а в теле в обоих случаях лежит канал. Вызывать создание при каждом чекауте безопасно: повтор не плодит дублей и не считается ошибкой. Поле `Address` у сети остаётся `null`, пока адрес не выделен, и после появления уже не меняется: `null` означает «ещё не готов», а не «адреса нет». Значение `MinimumDeposit == null` означает «сейчас невозможно рассчитать минимальный депозит», а не «минимума нет» — если принять его за ноль, плательщик отправит сумму ниже актуального порога, и такой депозит не зачислится. Наконец, `NextCursor` никогда не бывает пустым, даже на пустой странице: сохраняйте его и продолжайте с него при следующем опросе. Не крутите цикл до `null`, как это делает `IterateAsync` для списков: лента бесконечна, поэтому такой цикл либо повиснет навсегда, либо остановится на первой пустой странице и незаметно оставит сверку позади. `ConfirmedFrom` задаёт нижнюю границу только для самого первого запроса, а дальше продолжение всегда идёт по сохранённому курсору.

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

Передавайте в верификатор точные исходные байты запроса до разбора JSON. Никогда не передавайте секретный ключ API в браузер или мобильное приложение.

Все три события `payment_channel.deposit.*` несут полный объект `PaymentChannelDeposit` в поле `data`. Передайте его параметром типа — тот же обобщённый `ConstructEvent<TData>` справится без дополнительного кода десериализации:

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` обозначает конкретную доставку, а не платёж. Paymos создаёт отдельное событие со своим `EventId` для каждого подписанного вебхук-эндпоинта, и каждое следующее событие по тому же счёту или депозиту тоже получает новый `EventId`. Сохраняйте `EventId`, чтобы пропускать повторно доставленные запросы, но привязывайте зачисление средств и выдачу заказа к бизнес-идентификатору: счёту/заказу для событий по счетам и `Id` депозита для событий по депозитам. Записывайте этот ключ в той же транзакции БД, где обновляется заказ или баланс.

События `confirming` и `reorged` носят информационный характер и могут приходить не по порядку: `confirming` способен дойти уже после `confirmed` по тому же депозиту, а за `reorged` может прийти более поздний `confirmed`. Зачисляйте средства только по `payment_channel.deposit.confirmed` с `IsFinal == true` и не позволяйте информационным событиям откатывать статус уже подтверждённого депозита. Если выдать товар по `confirming`, реорганизация цепи (reorg) ещё может отменить перевод.

Полная документация:
https://paymos.io/ru/docs/server-sdks

## 401 и 403 — разные проблемы

**401** означает, что учётные данные отсутствуют, повреждены или не проходят проверку подписи — проверьте ключ или синхронизацию часов и остановите повторы.

**403** означает, что ключ принят, но в операции отказано по другой причине. Сюда попадают две принципиально разные ситуации:

- **для этого вызова нужен другой тип ключа** — `payout_key_required`, `payment_key_required`, `forbidden`;
- **с ключом всё в порядке, но состояние аккаунта или проекта запрещает запрос** — `whitelist_required`, `merchant_suspended`, `widget_inactive`, `terminal_not_enabled`, `not_sandbox`.

Если клиент указал адрес вывода, которого ещё нет в белом списке, — это второй случай: с вашими ключами всё нормально, и будить дежурного инженера из-за учётных данных незачем. Перед тем как реагировать на ошибку, всегда проверяйте поле `code`.

`PaymosApiException.Kind` возвращает `"permission"` для 403 и `"authentication"` для 401. Тип исключения при этом один и тот же — отличить случаи помогает строка категории.
