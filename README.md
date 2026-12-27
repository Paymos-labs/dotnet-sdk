# Paymos .NET SDK

**English** | [简体中文](README.zh-CN.md) | [Русский](README.ru.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [Türkçe](README.tr.md)

Official .NET 8+ client for the Paymos Merchant API, including static per-customer
wallets and their confirmed-deposit feed. Uses `HttpClient`, supports
`CancellationToken`, bounded `IAsyncEnumerable` cursor traversal, structured
errors, safe retries, HMAC signing, and raw-body webhook verification.

[![Watch: Paymos API Quickstart in 10 Minutes — Sandbox to Signed Webhooks](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **Video walkthrough (1:22, subtitles in 6 languages):** [Watch on YouTube](https://www.youtube.com/watch?v=aHQfHszuRBo)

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

### Product line items (`products[]`)

Set the optional `Products` `init` property (`1..50` `InvoiceProduct` items) on `CreateInvoiceRequest` to show purchase context on hosted checkout, or leave `Products` `null` for a compatible `amount-only` invoice. Each `InvoiceProduct` requires `Title` (<= 200 Unicode scalar values), positive int32 `Quantity`, and decimal string `UnitAmount` (in the invoice currency); `Description` (plain text, <= 2000 scalars) is an optional nullable `init` property and is omitted on the wire when `null`.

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

- **Authoritative `Amount`:** `Amount` is the exact order total and is never recomputed from `sum(Quantity * UnitAmount)`.
- **First-success replay:** the first successful `CreateAsync` freezes `Order.Products` on the invoice. Replaying the same `ExternalOrderId` with unchanged `(Amount, Currency, Network)` returns HTTP 200 with the original `Invoice` and `Order.Products`, even if `Products` changed; changing `(Amount, Currency, Network)` throws `PaymosApiException` with status `409` (`invoice_idempotency_conflict`). Legacy and `amount-only` invoices return `Order.Products == null`.
- **Webhooks:** signed invoice webhooks omit `products`.

Every operation returns strongly typed records. `ListAsync` returns one
`Page<T>`; `IterateAsync` exposes a bounded `IAsyncEnumerable<T>` that follows
cursors automatically. API failures throw `PaymosApiException` and
preserve status, problem code, field, response headers, body, error kind, and
`Retry-After`.

### Discovery and exchange rates

```csharp
// Public asset and network catalog — GET /v1/catalog (no API key or HMAC headers)
var catalog = await paymos.Catalog.GetAsync();

// Exchange rates — GET /v1/rates (Payment pk_ or Payout rk_ key)
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// Project payment methods and PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods (pk_ key)
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### Withdrawals, fee estimates, and idempotency

Use a Payout key (`rk_test_...` or `rk_live_...`) to inspect available networks, minimums, fees, and warm/cold destination estimates before creating a withdrawal:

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
        MaxFee: "2.00")); // optional fee ceiling
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// Withdrawal list items include optional TxHash and ExplorerUrl once broadcast
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

Passing `MaxFee` rejects a payout with `409 withdrawal_fee_exceeded` (`ex.ActualFee`, `ex.MaxFee`) when the live network fee exceeds your cap. `Withdrawals.CreateAsync` validates parameters strictly on replay: reusing `ExternalOrderId` with identical parameters returns HTTP `200` with `Idempotent-Replayed: true`, while changing parameters throws `PaymosApiException` (`409 withdrawal_idempotency_conflict`) exposing `ex.ExistingWithdrawalId` and `ex.ConflictingFields` (empty list by default on other errors).

A payment channel is one payer's reusable set of deposit addresses. Create it,
read its rails, then poll the confirmed-deposit feed and persist the cursor:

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

The feed and the deposit webhook report the same deposits, so both go through one
`CreditDepositAsync` keyed by the deposit's own `Id` (`pcd_...`). A sketch with a SQL
store (`credited_deposits.deposit_id` is the primary key; PostgreSQL syntax, Npgsql + Dapper):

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

Four things that bite a caller who guesses. Repeating the same `ExternalId`
returns the **same** channel — `200` instead of `201`, and both bodies are a
channel, so calling this on every checkout is safe: a repeat is not a duplicate
and not an error. A rail's `Address` is null until that rail finishes
provisioning and never changes once set, so null means "not yet", not "no
address". A null `MinimumDeposit` means "we cannot quote a minimum right now",
never "there is no minimum" — reading it as zero is how a merchant accepts a
deposit that lands below the live minimum and is never credited. And
`NextCursor` is never empty, not even on a page with no items: store it and
resume from it, and never loop until it is null the way `IterateAsync` ends a
list, because that loop either spins forever or stops on the first quiet page
and leaves reconciliation silently behind. `ConfirmedFrom` is the first poll's
lower bound only; afterwards the stored cursor is the resume mechanism.

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

Pass the exact request bytes to the verifier before parsing JSON. Never expose
the API secret to browser or mobile code.

The three `payment_channel.deposit.*` events each carry a full `PaymentChannelDeposit`
as their `data`, so pass it as the type argument — the same generic `ConstructEvent<TData>`
above needs no new decoding code:

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` identifies one delivery, not one payment. Paymos creates a separate event, with
its own `EventId`, for every webhook endpoint subscribed to the event, and every later
event about the same invoice or deposit has its own `EventId` too. Store `EventId` to skip
a redelivered request, but key money and fulfilment on the business identity: the
invoice/order for invoice events, the deposit `Id` for deposit events. Write that key in
the same database transaction as the order or balance change.

`confirming` and `reorged` are advisory and may arrive out of order — a `confirming` can
land after the `confirmed` for the same deposit, and a `reorged` can be superseded by a
later `confirmed`. Credit only on `payment_channel.deposit.confirmed` with `IsFinal`
true, and never let an advisory event regress a deposit already known to be confirmed.
Crediting on `confirming` releases goods against money a reorg can still take back.

Full documentation:
https://paymos.io/docs/server-sdks

## 401 and 403 are different problems

A **401** means the credential is absent, malformed or unverifiable — fix the key or the signing
clock, and stop retrying.

A **403** means the credential was accepted and something else refused. It covers two very
different situations:

- **the key is wrong for this call** — `payout_key_required`, `payment_key_required`,
  `forbidden`;
- **the key is fine, the account or project state says no** — `whitelist_required`,
  `merchant_suspended`, `widget_inactive`, `terminal_not_enabled`, `not_sandbox`.

A customer entering a payout address that is not whitelisted yet is the second kind: nothing is
wrong with your credentials, and paging the on-call engineer about them is the wrong move. Always
switch on the error `code` before deciding what to do.

`PaymosApiException.Kind` is `"permission"` for 403 and `"authentication"` for 401. Both remain the
same exception type — only the category string tells them apart.
