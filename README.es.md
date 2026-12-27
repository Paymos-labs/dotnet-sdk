# SDK de Paymos para .NET

[English](README.md) | [简体中文](README.zh-CN.md) | [Русский](README.ru.md) | **Español** | [Deutsch](README.de.md) | [Türkçe](README.tr.md)

Cliente oficial de .NET 8+ para la Paymos Merchant API, con soporte para carteras estáticas por cliente y su flujo de depósitos confirmados. Utiliza `HttpClient` y ofrece soporte para `CancellationToken`, recorrido acotado por cursor mediante `IAsyncEnumerable`, errores estructurados, reintentos seguros, firma HMAC y verificación de webhooks sobre el cuerpo sin procesar.

[![Ver vídeo: inicio rápido de la API de Paymos en 10 minutos — del entorno sandbox a webhooks firmados](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **Recorrido en vídeo (1:22, subtítulos en 6 idiomas):** [Ver en YouTube](https://www.youtube.com/watch?v=aHQfHszuRBo)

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

### Líneas de producto (`products[]`)

Configura la propiedad opcional `init` `Products` (`1..50` elementos `InvoiceProduct`) en `CreateInvoiceRequest` para mostrar el detalle de la compra en el checkout alojado, o deja `Products` como `null` para crear una factura compatible solo con importe (`amount-only`). Cada `InvoiceProduct` requiere `Title` (<= 200 valores escalares Unicode), `Quantity` entero positivo de 32 bits (`int32`) y `UnitAmount` como cadena decimal (en la divisa de la factura); `Description` (texto plano, <= 2000 valores escalares) es una propiedad `init` opcional y anulable que se omite en la transmisión cuando es `null`.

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

- **`Amount` autoritativo:** `Amount` es el total exacto del pedido y nunca se recalcula a partir de `sum(Quantity * UnitAmount)`.
- **Repetición del primer éxito:** la primera llamada exitosa a `CreateAsync` congela `Order.Products` en la factura. Repetir el mismo `ExternalOrderId` con `(Amount, Currency, Network)` sin cambios devuelve HTTP 200 con la `Invoice` y `Order.Products` originales, incluso si `Products` ha cambiado; modificar `(Amount, Currency, Network)` lanza `PaymosApiException` con estado `409` (`invoice_idempotency_conflict`). Las facturas heredadas y `amount-only` devuelven `Order.Products == null`.
- **Webhooks:** los webhooks de factura firmados omiten `products`.

Cada operación devuelve `record` fuertemente tipados. `ListAsync` devuelve una página `Page<T>`; `IterateAsync` expone un `IAsyncEnumerable<T>` acotado que sigue los cursores automáticamente. Los fallos de la API lanzan `PaymosApiException` y conservan el código de estado, el código de error del problema, el campo, las cabeceras de respuesta, el cuerpo, el tipo de error y `Retry-After`.

### Catálogo, tipos de cambio y métodos de pago

```csharp
// Catálogo público de activos y redes — GET /v1/catalog (sin clave API ni cabeceras HMAC)
var catalog = await paymos.Catalog.GetAsync();

// Tipos de cambio — GET /v1/rates (clave Payment pk_ o Payout rk_)
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// Métodos de pago del proyecto y PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods (clave pk_)
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### Retiros, estimación de comisión e idempotencia

Usa una clave Payout (`rk_test_...` o `rk_live_...`) para consultar redes disponibles, mínimos, comisiones y la estimación `warm`/`cold` antes de crear un retiro:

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
        MaxFee: "2.00")); // límite máximo de comisión opcional
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// Los elementos de Withdrawals.ListAsync incluyen TxHash y ExplorerUrl opcionales al difundirse
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

Pasar `MaxFee` rechaza el retiro con `409 withdrawal_fee_exceeded` (`ex.ActualFee`, `ex.MaxFee`) si la comisión real supera ese tope. `Withdrawals.CreateAsync` valida estrictamente los parámetros al reintentar: repetir el mismo `ExternalOrderId` con parámetros idénticos devuelve HTTP `200` con `Idempotent-Replayed: true`, mientras que cambiar parámetros lanza `PaymosApiException` (`409 withdrawal_idempotency_conflict`) con `ex.ExistingWithdrawalId` y `ex.ConflictingFields` (lista vacía por defecto en otros errores).

Un canal de pago es el conjunto reutilizable de direcciones de depósito de un pagador. Créalo, lee sus redes y luego consulta periódicamente el flujo de depósitos confirmados guardando el cursor:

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

El flujo de depósitos y el webhook de depósitos informan sobre los mismos depósitos, por lo que ambos deben pasar por un único `CreditDepositAsync` identificado por el `Id` propio del depósito (`pcd_...`). Ejemplo con almacenamiento SQL (`credited_deposits.deposit_id` como clave primaria; sintaxis PostgreSQL, Npgsql + Dapper):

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

Cuatro detalles que suelen causar problemas si se hacen suposiciones. Repetir el mismo `ExternalId` devuelve el **mismo** canal — `200` en lugar de `201`, y ambos cuerpos representan un canal, por lo que llamarlo en cada checkout es seguro: una repetición no crea un duplicado ni genera un error. El campo `Address` de una red es `null` hasta que termina su aprovisionamiento y nunca cambia una vez asignado, de modo que `null` significa «todavía no», no «sin dirección». Un `MinimumDeposit` nulo significa «no podemos cotizar un mínimo en este momento», nunca «no hay mínimo»: interpretarlo como cero hace que un comercio acepte un depósito por debajo del mínimo vigente que nunca se acreditará. Además, `NextCursor` nunca está vacío, ni siquiera en una página sin elementos: guárdalo y reanuda desde ahí, sin iterar hasta que sea `null` como hace `IterateAsync` con una lista, ya que ese bucle o gira infinitamente o se detiene en la primera página vacía dejando la conciliación retrasada en silencio. `ConfirmedFrom` solo fija el límite inferior de la primera consulta; a partir de entonces, el cursor almacenado es el mecanismo de reanudación.

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

Pasa los bytes exactos de la solicitud al verificador antes de analizar el JSON. Nunca expongas el secreto de la API en código de navegador o aplicaciones móviles.

Los tres eventos `payment_channel.deposit.*` incluyen un objeto completo `PaymentChannelDeposit` en `data`, así que pásalo como argumento de tipo; el mismo método genérico `ConstructEvent<TData>` de arriba no requiere código de decodificación adicional:

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` identifica una entrega, no un pago. Paymos crea un evento distinto, con su propio `EventId`, para cada endpoint de webhook suscrito al evento, y cada evento posterior sobre la misma factura o depósito también tiene su propio `EventId`. Almacena `EventId` para omitir solicitudes reentregadas, pero vincula los fondos y la entrega del pedido a la identidad de negocio: la factura/pedido para eventos de factura y el `Id` del depósito para eventos de depósito. Escribe esa clave dentro de la misma transacción de base de datos que el cambio de pedido o saldo.

`confirming` y `reorged` son informativos y pueden llegar desordenados: un `confirming` puede aterrizar después de `confirmed` para el mismo depósito, y un `reorged` puede quedar sustituido por un `confirmed` posterior. Acredita únicamente al recibir `payment_channel.deposit.confirmed` con `IsFinal` en `true`, y nunca permitas que un evento informativo haga retroceder un depósito que ya sabes confirmado. Acreditar en `confirming` libera bienes frente a fondos que una reorganización de cadena (reorg) aún puede revertir.

Documentación completa:
https://paymos.io/es/docs/server-sdks

## 401 y 403 son problemas distintos

Un **401** significa que la credencial falta, tiene formato incorrecto o no se puede verificar: corrige la clave o el reloj de firma y deja de reintentar.

Un **403** significa que la credencial fue aceptada y otra regla rechazó la solicitud. Cubre dos situaciones muy distintas:

- **la clave no corresponde a esta llamada** — `payout_key_required`, `payment_key_required`, `forbidden`;
- **la clave es correcta, pero el estado de la cuenta o del proyecto no lo permite** — `whitelist_required`, `merchant_suspended`, `widget_inactive`, `terminal_not_enabled`, `not_sandbox`.

Un cliente que introduce una dirección de retiro que aún no está en la lista blanca pertenece al segundo caso: tus credenciales no tienen ningún fallo, y avisar al ingeniero de guardia por ellas es un error. Evalúa siempre el `code` del error antes de decidir qué hacer.

`PaymosApiException.Kind` devuelve `"permission"` para 403 y `"authentication"` para 401. Ambos siguen siendo el mismo tipo de excepción: solo la cadena de categoría los diferencia.
