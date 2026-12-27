# Paymos .NET SDK

[English](README.md) | [简体中文](README.zh-CN.md) | [Русский](README.ru.md) | [Español](README.es.md) | **Deutsch** | [Türkçe](README.tr.md)

Offizieller .NET-8+-Client für die Paymos Merchant API, einschließlich statischer Kunden-Wallets und deren Feed bestätigter Einzahlungen. Basiert auf `HttpClient` und unterstützt `CancellationToken`, begrenztes Cursor-Paging über `IAsyncEnumerable`, strukturierte Fehler, sichere Wiederholungsversuche, HMAC-Signierung sowie Webhook-Signaturprüfung anhand des unveränderten Request-Bodys.

[![Video ansehen: Paymos-API-Schnellstart in 10 Minuten — von der Sandbox bis zu signierten Webhooks](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **Video-Walkthrough (1:22, Untertitel in 6 Sprachen):** [Auf YouTube ansehen](https://www.youtube.com/watch?v=aHQfHszuRBo)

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

### Produktpositionen (`products[]`)

Setzen Sie die optionale `init`-Eigenschaft `Products` (`1..50` `InvoiceProduct`-Einträge) auf `CreateInvoiceRequest`, um Kaufdetails auf der gehosteten Checkout-Seite anzuzeigen, oder lassen Sie `Products` auf `null` für eine kompatible reine Betragsrechnung (`amount-only`). Jedes `InvoiceProduct` benötigt `Title` (<= 200 Unicode-Skalarwerte), eine positive 32-Bit-Ganzzahl `Quantity` und eine Dezimalzeichenkette `UnitAmount` (in der Rechnungswährung); `Description` (Klartext, <= 2000 Skalarwerte) ist eine optionale nullable `init`-Eigenschaft und wird bei `null` nicht übertragen.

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

- **Maßgeblicher `Amount`:** `Amount` ist der exakte Gesamtbetrag der Bestellung und wird niemals aus `sum(Quantity * UnitAmount)` neu berechnet.
- **Replay des ersten Erfolgs:** Der erste erfolgreiche Aufruf von `CreateAsync` friert `Order.Products` auf der Rechnung ein. Eine Wiederholung derselben `ExternalOrderId` mit unverändertem `(Amount, Currency, Network)` liefert HTTP 200 mit dem ursprünglichen `Invoice` und `Order.Products`, selbst wenn `Products` geändert wurde; eine Änderung von `(Amount, Currency, Network)` wirft eine `PaymosApiException` mit Status `409` (`invoice_idempotency_conflict`). Ältere Rechnungen und `amount-only`-Rechnungen liefern `Order.Products == null`.
- **Webhooks:** Signierte Rechnungs-Webhooks enthalten kein `products`-Feld.

Jede Operation liefert stark typisierte Records zurück. `ListAsync` gibt eine einzelne Seite `Page<T>` zurück; `IterateAsync` stellt ein begrenztes `IAsyncEnumerable<T>` bereit, das Cursorn automatisch folgt. API-Fehler werfen `PaymosApiException` und bewahren HTTP-Status, Problemcode, Feld, Antwort-Header, Body, Fehlerkategorie sowie `Retry-After`.

### Katalog, Wechselkurse und Zahlungsmethoden

```csharp
// Öffentlicher Asset- und Netzwerkkatalog — GET /v1/catalog (ohne API-Key und HMAC-Header)
var catalog = await paymos.Catalog.GetAsync();

// Wechselkurse — GET /v1/rates (Payment-Key pk_ oder Payout-Key rk_)
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// Projekt-Zahlungsmethoden und PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods (pk_-Schlüssel)
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### Auszahlungen, Gebührenschätzung und Idempotenz

Prüfen Sie mit einem Payout-Schlüssel (`rk_test_...` oder `rk_live_...`) verfügbare Netzwerke, Mindestbeträge, Gebühren und eine Warm/Cold-Schätzung vor der Auszahlung:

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
        MaxFee: "2.00")); // optionale Gebührenobergrenze
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// Nach dem Broadcast enthalten Listeneinträge optional TxHash und ExplorerUrl
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

Mit `MaxFee` lehnt der Server die Auszahlung per `409 withdrawal_fee_exceeded` (`ex.ActualFee`, `ex.MaxFee`) ab, falls die aktuelle Gebühr darüber liegt. `Withdrawals.CreateAsync` prüft Parameter bei Wiederholungen strikt: dieselbe `ExternalOrderId` mit identischen Parametern liefert HTTP `200` samt `Idempotent-Replayed: true`, während abweichende Parameter `PaymosApiException` (`409 withdrawal_idempotency_conflict`) mit `ex.ExistingWithdrawalId` und `ex.ConflictingFields` (bei anderen Fehlern standardmäßig leer) auslösen.

Ein Zahlungskanal ist ein wiederverwendbarer Satz von Einzahlungsadressen für genau einen Zahler. Erstellen Sie ihn, lesen Sie seine Netzwerke aus und rufen Sie anschließend regelmäßig den Feed bestätigter Einzahlungen ab, wobei Sie den Cursor speichern:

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

Sowohl der Feed als auch der Einzahlungs-Webhook melden dieselben Einzahlungen; daher laufen beide über eine einzige `CreditDepositAsync`-Methode, die über die eigene `Id` der Einzahlung (`pcd_...`) dedupliziert wird. Eine Skizze mit SQL-Speicher (`credited_deposits.deposit_id` als Primärschlüssel; PostgreSQL-Syntax, Npgsql + Dapper):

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

Vier Punkte, über die man stolpert, wenn man annimmt statt nachliest. Das Wiederholen derselben `ExternalId` liefert **denselben** Kanal zurück — Status `200` statt `201`, und beide Antworten enthalten einen Kanal; der Aufruf bei jedem Checkout ist also sicher: Eine Wiederholung erzeugt weder ein Duplikat noch einen Fehler. Die `Address` eines Netzwerks bleibt `null`, bis die Bereitstellung abgeschlossen ist, und ändert sich danach nie wieder — `null` bedeutet „noch nicht bereit“, nicht „keine Adresse“. Ein `MinimumDeposit` von `null` bedeutet „derzeit kann kein Mindestbetrag angegeben werden“, niemals „kein Mindestbetrag“ — wer es als Null interpretiert, akzeptiert Einzahlungen unterhalb des aktuellen Minimums, die nie gutgeschrieben werden. Und `NextCursor` ist niemals leer, nicht einmal auf einer Seite ohne Einträge: Speichern Sie ihn und setzen Sie beim nächsten Abruf dort fort, statt bis `null` zu iterieren wie bei `IterateAsync` für Listen. Eine solche Schleife läuft entweder endlos weiter oder bricht auf der ersten ruhigen Seite ab und lässt den Abgleich unbemerkt zurückfallen. `ConfirmedFrom` legt nur die Untergrenze für den allerersten Abruf fest; danach übernimmt der gespeicherte Cursor die Fortsetzung.

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

Übergeben Sie dem Verifier die exakten Request-Bytes noch vor dem JSON-Parsing. Geben Sie das API-Secret niemals in Browser- oder Mobile-Code preis.

Alle drei `payment_channel.deposit.*`-Events tragen ein vollständiges `PaymentChannelDeposit` im Feld `data`. Übergeben Sie es direkt als Typparameter — das generische `ConstructEvent<TData>` von oben benötigt keinen zusätzlichen Dekodierungscode:

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` identifiziert eine einzelne Zustellung, keine Zahlung. Paymos erzeugt für jeden abonnierten Webhook-Endpunkt ein eigenes Event mit eigener `EventId`, und jedes spätere Event zu derselben Rechnung oder Einzahlung erhält ebenfalls eine eigene `EventId`. Speichern Sie `EventId`, um erneut zugestellte Requests zu überspringen, verknüpfen Sie Guthaben und Auftragsabwicklung jedoch an die fachliche Identität: die Rechnung/Bestellung bei Rechnungs-Events und die Einzahlungs-`Id` bei Einzahlungs-Events. Schreiben Sie diesen Schlüssel in derselben Datenbanktransaktion wie die Bestell- oder Saldenänderung.

`confirming` und `reorged` sind rein hinweisend und können außerhalb der Reihenfolge eintreffen — ein `confirming` kann nach dem `confirmed` derselben Einzahlung ankommen, und ein `reorged` kann durch ein späteres `confirmed` abgelöst werden. Schreiben Sie Beträge ausschließlich bei `payment_channel.deposit.confirmed` mit `IsFinal == true` gut und lassen Sie niemals zu, dass ein hinweisendes Event eine bereits als bestätigt bekannte Einzahlung zurücksetzt. Eine Gutschrift schon bei `confirming` gibt Waren für Mittel frei, die ein Reorg noch zurückrollen kann.

Vollständige Dokumentation:
https://paymos.io/de/docs/server-sdks

## 401 und 403 sind unterschiedliche Probleme

Ein **401** bedeutet, dass die Zugangsdaten fehlen, fehlerhaft formatiert sind oder nicht verifiziert werden können — korrigieren Sie den Schlüssel oder die Systemuhr für die Signierung und brechen Sie weitere Wiederholungen ab.

Ein **403** bedeutet, dass der Schlüssel akzeptiert wurde, aber etwas anderes die Anfrage abgelehnt hat. Dahinter verbergen sich zwei völlig verschiedene Situationen:

- **falscher Schlüsseltyp für diesen Aufruf** — `payout_key_required`, `payment_key_required`, `forbidden`;
- **der Schlüssel stimmt, aber der Konto- oder Projektstatus lehnt ab** — `whitelist_required`, `merchant_suspended`, `widget_inactive`, `terminal_not_enabled`, `not_sandbox`.

Wenn ein Kunde eine Auszahlungsadresse eingibt, die noch nicht auf der Whitelist steht, liegt der zweite Fall vor: Mit Ihren Zugangsdaten ist alles in Ordnung, und deswegen den Bereitschaftsdienst zu alarmieren wäre der falsche Schritt. Werten Sie immer zuerst den Fehler-`code` aus, bevor Sie Maßnahmen einleiten.

`PaymosApiException.Kind` hat bei 403 den Wert `"permission"` und bei 401 den Wert `"authentication"`. Beide bleiben derselbe Exception-Typ — nur die Kategorie-Zeichenkette unterscheidet sie.
