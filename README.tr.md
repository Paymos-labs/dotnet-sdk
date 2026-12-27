# Paymos .NET SDK

[English](README.md) | [简体中文](README.zh-CN.md) | [Русский](README.ru.md) | [Español](README.es.md) | [Deutsch](README.de.md) | **Türkçe**

Paymos Merchant API için müşteriye özel statik cüzdanlar ve onaylı yatırma akışı dâhil resmî .NET 8+ istemcisi. `HttpClient` kullanır; `CancellationToken`, sınırlı `IAsyncEnumerable` imleç (cursor) gezintisi, yapılandırılmış hatalar, güvenli yeniden denemeler, HMAC imzalama ve ham istek gövdesi üzerinden webhook doğrulama desteği sunar.

[![İzleyin: 10 Dakikada Paymos API Hızlı Başlangıç — Sandbox'tan İmzalı Webhook'lara](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **Video anlatım (1:22, 6 dilde altyazılı):** [YouTube'da izleyin](https://www.youtube.com/watch?v=aHQfHszuRBo)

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

### Ürün kalemleri (`products[]`)

Barındırılan ödeme sayfasında satın alma ayrıntılarını göstermek için `CreateInvoiceRequest` üzerinde isteğe bağlı `Products` `init` özelliğini (`1..50` adet `InvoiceProduct` öğesi) ayarlayın veya uyumlu, yalnızca tutar içeren (`amount-only`) bir fatura oluşturmak için `Products` değerini `null` bırakın. Her `InvoiceProduct` için `Title` (<= 200 Unicode skaler değeri), pozitif 32 bit tam sayı `Quantity` ve ondalık dize `UnitAmount` (fatura para biriminde) zorunludur; `Description` (düz metin, <= 2000 skaler) isteğe bağlı, null alabilen bir `init` özelliğidir ve `null` olduğunda istek gövdesine dâhil edilmez.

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

- **Yetkili `Amount`:** `Amount`, siparişin kesin toplam tutarıdır ve asla `sum(Quantity * UnitAmount)` üzerinden yeniden hesaplanmaz.
- **İlk başarı tekrarı:** İlk başarılı `CreateAsync` çağrısı, fatura üzerindeki `Order.Products` alanını sabitler. Aynı `ExternalOrderId` değerini değişmemiş `(Amount, Currency, Network)` ile yeniden göndermek, `Products` değişmiş olsa bile orijinal `Invoice` ve `Order.Products` ile HTTP 200 döndürür; `(Amount, Currency, Network)` alanlarını değiştirmek ise `409` (`invoice_idempotency_conflict`) durum kodlu `PaymosApiException` fırlatır. Eski ve `amount-only` faturalar `Order.Products == null` döndürür.
- **Webhook'lar:** İmzalı fatura webhook'ları `products` alanını içermez.

Her işlem güçlü tipli `record` nesneleri döndürür. `ListAsync` tek bir `Page<T>` sayfası döndürür; `IterateAsync`, imleçleri otomatik olarak takip eden sınırlı bir `IAsyncEnumerable<T>` sunar. API hataları `PaymosApiException` fırlatır ve durum kodunu, sorun kodunu, alan adını, yanıt başlıklarını, gövdeyi, hata türünü ve `Retry-After` değerini korur.

### Katalog, kurlar ve ödeme yöntemleri

```csharp
// Herkese açık varlık ve ağ kataloğu — GET /v1/catalog (API anahtarı veya HMAC başlığı olmadan)
var catalog = await paymos.Catalog.GetAsync();

// Güncel kurlar — GET /v1/rates (Payment pk_ veya Payout rk_ anahtarı)
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// Proje ödeme yöntemleri ve PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods (pk_ anahtarı)
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### Çekimler, komisyon tahmini ve idempotans

Çekim oluşturmadan önce bir Payout anahtarıyla (`rk_test_...` veya `rk_live_...`) uygun ağları, alt limitleri, komisyonları ve `warm`/`cold` hedef tahminini kontrol edin:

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
        MaxFee: "2.00")); // isteğe bağlı komisyon tavanı
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// Çekim ağa yayınlandıktan sonra liste öğelerinde TxHash ve ExplorerUrl yer alır
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

`MaxFee` tanımlandığında canlı ağ komisyonu tavanı aşarsa işlem `409 withdrawal_fee_exceeded` (`ex.ActualFee`, `ex.MaxFee`) ile reddedilir. `Withdrawals.CreateAsync` tekrarda parametreleri sıkı biçimde doğrular: aynı `ExternalOrderId` ve birebir aynı parametrelerle tekrar çağrı HTTP `200` ile `Idempotent-Replayed: true` döndürür; farklı parametrelerde `PaymosApiException` (`409 withdrawal_idempotency_conflict`, `ex.ExistingWithdrawalId` ve diğer hatalarda varsayılan olarak boş liste dönen `ex.ConflictingFields`) fırlatılır.

Ödeme kanalı, tek bir ödeyiciye ait yeniden kullanılabilir yatırma adresleri kümesidir. Kanalı oluşturun, ağlarını okuyun, ardından onaylı yatırma akışını düzenli olarak sorgulayıp imleci kaydedin:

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

Yatırma akışı ve yatırma webhook'u aynı yatırma işlemlerini bildirir; bu nedenle her ikisi de yatırma işleminin kendi `Id` (`pcd_...`) değeriyle anahtarlanan tek bir `CreditDepositAsync` metodundan geçmelidir. SQL veritabanıyla örnek bir taslak (`credited_deposits.deposit_id` birincil anahtardır; PostgreSQL söz dizimi, Npgsql + Dapper):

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

Varsayımla hareket eden entegratörlerin takıldığı dört nokta vardır. Aynı `ExternalId` ile tekrar çağrı yapmak **aynı** kanalı döndürür — `201` yerine `200` döner ve her iki yanıt gövdesi de kanaldır; bu nedenle her ödeme adımında çağırmak güvenlidir, tekrar çağrı ne kopya oluşturur ne de hata verir. Bir ağın `Address` alanı, o ağın provizyonu tamamlanana kadar `null` kalır ve atandıktan sonra asla değişmez; dolayısıyla `null`, "adres yok" değil "henüz hazır değil" anlamına gelir. `null` bir `MinimumDeposit` değeri hiçbir zaman "alt limit yok" demek değildir, "şu anda minimum tutar belirlenemiyor" demektir — bunu sıfır gibi okumak, üye iş yerinin canlı minimum tutarın altında kalan ve asla hesaba geçmeyecek bir yatırmayı kabul etmesine yol açar. Ayrıca `NextCursor`, öğe içermeyen bir sayfada bile asla boş değildir: bunu saklayın ve sonraki sorguda buradan devam edin; `IterateAsync`'in bir listeyi bitirdiği gibi `null` olana kadar döngü kurmayın, çünkü böyle bir döngü ya sonsuza dek döner ya da ilk boş sayfada durarak mutabakatı sessizce geride bırakır. `ConfirmedFrom` yalnızca ilk sorgunun alt sınırıdır; sonrasında devam etme mekanizması saklanan imleçtir.

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

JSON ayrıştırmadan önce tam olarak ham istek baytlarını doğrulayıcıya iletin. API gizli anahtarını asla tarayıcı veya mobil uygulama kodunda açığa çıkarmayın.

Üç `payment_channel.deposit.*` olayının her biri `data` alanında tam bir `PaymentChannelDeposit` taşır; bunu tür argümanı olarak geçmeniz yeterlidir — yukarıdaki aynı genel `ConstructEvent<TData>` metodu yeni bir çözümleme kodu gerektirmez:

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` tek bir ödemeyi değil, tek bir teslimatı tanımlar. Paymos, olaya abone olan her webhook uç noktası için kendi `EventId` değerine sahip ayrı bir olay oluşturur ve aynı fatura ya da yatırmaya ilişkin sonraki her olayın da kendi `EventId` değeri olur. Yeniden gönderilen bir isteği atlamak için `EventId` değerini saklayın, ancak bakiye kaydını ve sipariş teslimini iş kimliğine bağlayın: fatura olayları için fatura/sipariş, yatırma olayları için yatırma `Id` değeri. Bu anahtarı sipariş veya bakiye güncellemesiyle aynı veritabanı işlemi (transaction) içinde yazın.

`confirming` ve `reorged` bilgilendirme amaçlıdır ve sırasız ulaşabilir — aynı yatırma için `confirming`, `confirmed` olayından sonra gelebilir ve bir `reorged` olayı daha sonraki bir `confirmed` ile geçersiz kılınabilir. Yalnızca `IsFinal` değeri `true` olan `payment_channel.deposit.confirmed` olayında bakiye ekleyin ve bilgilendirme amaçlı bir olayın zaten onaylandığını bildiğiniz bir yatırmayı geri almasına asla izin vermeyin. `confirming` aşamasında bakiye eklemek, bir zincir yeniden düzenlemesinin (reorg) hâlâ geri alabileceği fonlar karşılığında ürün teslim etmek anlamına gelir.

Tam dokümantasyon:
https://paymos.io/tr/docs/server-sdks

## 401 ve 403 farklı sorunlardır

**401**, kimlik bilgisinin eksik, bozuk veya doğrulanamaz olduğu anlamına gelir — anahtarı ya da imzalama saatini düzeltin ve yeniden denemeyi durdurun.

**403**, kimlik bilgisinin kabul edildiği ancak başka bir kuralın isteği reddettiği anlamına gelir. Çok farklı iki durumu kapsar:

- **bu çağrı için yanlış anahtar türü kullanılmıştır** — `payout_key_required`, `payment_key_required`, `forbidden`;
- **anahtar doğrudur ancak hesap veya proje durumu izin vermemektedir** — `whitelist_required`, `merchant_suspended`, `widget_inactive`, `terminal_not_enabled`, `not_sandbox`.

Bir müşterinin henüz beyaz listede (whitelist) olmayan bir çekim adresi girmesi ikinci duruma girer: kimlik bilgilerinizde hiçbir sorun yoktur ve bunun için nöbetçi mühendisi uyandırmak yanlış bir adımdır. Ne yapacağınıza karar vermeden önce her zaman hata `code` değerine göre dallanın.

`PaymosApiException.Kind`, 403 için `"permission"`, 401 için `"authentication"` değerini alır. Her ikisi de aynı istisna türü olarak kalır — onları yalnızca kategori dizesi ayırır.
