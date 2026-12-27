# Paymos .NET SDK — .NET 稳定币支付 API 客户端

[English](README.md) | **简体中文** | [Русский](README.ru.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [Türkçe](README.tr.md)

Paymos 商户 API 的官方 .NET 8+ 客户端，支持客户专属静态钱包及已确认充值记录流。基于 `HttpClient` 构建，支持 `CancellationToken`、有界 `IAsyncEnumerable` 游标遍历、结构化错误、安全重试、HMAC-SHA256 请求签名以及原始请求体 Webhook 签名验证。

[![观看视频：10 分钟上手 Paymos API — 从沙盒到签名 Webhook](https://i.ytimg.com/vi/aHQfHszuRBo/maxresdefault.jpg)](https://www.youtube.com/watch?v=aHQfHszuRBo)

> **视频演示（1:22，含 6 种语言字幕）：** [在 YouTube 上观看](https://www.youtube.com/watch?v=aHQfHszuRBo)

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

### 商品明细项（`products[]`）

可在 `CreateInvoiceRequest` 上设置可选的 `Products` `init` 属性（`1..50` 个 `InvoiceProduct` 条目），在托管收银台展示购买明细；若省略或保持 `Products` 为 `null`，则以兼容的纯金额（`amount-only`）账单模式创建。每个 `InvoiceProduct` 必须包含 `Title`（不超过 200 个 Unicode 标量值）、正 32 位整数 `Quantity` 以及十进制字符串 `UnitAmount`（计价币种与账单币种一致）；`Description`（纯文本，不超过 2000 个标量值）为可选的可空 `init` 属性，值为 `null` 时不会序列化到请求体中。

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

- **以 `Amount` 为准：** `Amount` 是精确的订单总额，服务端绝不会根据 `sum(Quantity * UnitAmount)` 重新计算。
- **首次成功重放：** 首次成功调用 `CreateAsync` 会将 `Order.Products` 固化在账单上。使用相同的 `ExternalOrderId` 和未变更的 `(Amount, Currency, Network)` 发起幂等重放时，即使 `Products` 有变化，服务端也会返回 HTTP 200 以及原始的 `Invoice` 和 `Order.Products`；若修改了 `(Amount, Currency, Network)`，则会抛出状态码为 `409`（`invoice_idempotency_conflict`）的 `PaymosApiException`。历史账单及 `amount-only` 账单返回的 `Order.Products == null`。
- **Webhook：** 签名后的账单 Webhook 不包含 `products` 字段。

所有接口操作均返回强类型 record。`ListAsync` 返回单页 `Page<T>`；`IterateAsync` 提供有界 `IAsyncEnumerable<T>`，自动跟随游标翻页。API 请求失败时抛出 `PaymosApiException`，完整保留状态码、问题错误码、字段名、响应头、响应体、错误分类以及 `Retry-After`。

### 目录查询、汇率与项目支付方式

```csharp
// 公开资产与网络目录 — GET /v1/catalog（不发送 API 密钥或 HMAC 请求头）
var catalog = await paymos.Catalog.GetAsync();

// 实时汇率 — GET /v1/rates（支持 pk_ 或 rk_ 密钥）
var rates = await paymos.Rates.GetAsync(new RatesOptions(
    Currency: ["USDT", "USDC"],
    Fiat: ["USD", "EUR"]));

// 项目支付方式与 PaymentWindowSeconds — GET /v1/projects/{project_id}/payment-methods（需要 pk_ 密钥）
var methods = await paymos.Projects.PaymentMethodsAsync("prj_...");
Console.WriteLine($"{methods.PaymentWindowSeconds}s, {methods.Items.Count} methods");
```

### 提现、费用预估与幂等校验

发起提现前，使用出款密钥（`rk_test_...` 或 `rk_live_...`）查询可用网络、最低限额、手续费以及目标地址的 `warm`/`cold` 预估：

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
        MaxFee: "2.00")); // 可选手续费上限
}
catch (PaymosApiException ex) when (ex.StatusCode == 409)
{
    if (ex.Code == "withdrawal_fee_exceeded")
        Console.WriteLine($"{ex.ActualFee} > {ex.MaxFee}");
    else if (ex.Code == "withdrawal_idempotency_conflict")
        Console.WriteLine($"{ex.ExistingWithdrawalId}: {string.Join(", ", ex.ConflictingFields)}");
    throw;
}

// 广播上链后，提现列表条目包含可选的 TxHash 与 ExplorerUrl
var page = await paymos.Withdrawals.ListAsync(new WithdrawalListOptions(
    Limit: 20,
    Status: [WithdrawalStatus.Completed]));
foreach (var item in page.Items)
    Console.WriteLine($"{item.WithdrawalId} {item.TxHash} {item.ExplorerUrl}");
```

传入 `MaxFee` 可在实时手续费超过上限时直接拒绝出款（`409 withdrawal_fee_exceeded`，附带 `ex.ActualFee` 与 `ex.MaxFee`）。`Withdrawals.CreateAsync` 在重放时严格校验参数：相同 `ExternalOrderId` 且参数完全一致返回 HTTP `200` 与 `Idempotent-Replayed: true`，参数不一致则抛出 `PaymosApiException`（`409 withdrawal_idempotency_conflict`），可通过 `ex.ExistingWithdrawalId` 和 `ex.ConflictingFields`（其他错误默认为空列表）查看冲突详情。

支付通道（Payment Channel）是为单个付款方分配的一组可长期复用的充值地址。创建通道、读取各网络地址，随后轮询已确认充值记录流并持久化游标：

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

充值记录流与充值 Webhook 上报的是同一批充值，因此两条路径都应统一走同一个以充值自身 `Id`（`pcd_...`）作为幂等键的 `CreditDepositAsync`。下面给出基于 SQL 数据库的参考实现（`credited_deposits.deposit_id` 为主键；PostgreSQL 语法，Npgsql + Dapper）：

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

接入时容易踩坑的四个细节：重复传入相同的 `ExternalId` 会返回**同一个**通道——状态码是 `200` 而非 `201`，两种响应体都是通道对象，因此每次结账直接调用都是安全的，既不会重复创建也不会报错。某个网络通道的 `Address` 在地址分配完成前为 `null`，一旦生成便永不变更，因此 `null` 表示“尚未就绪”，而不是“无地址”。`MinimumDeposit` 为 `null` 表示“当前无法给出最小充值额报价”，绝不代表“没有最低限额”——把它当成 0 会导致商户接受低于实时最小额度的充值，而这类充值不会被入账。最后，`NextCursor` 永远不为空，即便该页没有任何数据也是如此：请保存它并在下次轮询时从该游标继续，切勿像 `IterateAsync` 遍历列表那样循环到 `null` 为止，因为充值记录流没有尾页，这样的循环要么无限空转，要么在遇到第一个空闲页时提前退出，导致对账在不知不觉中落后。`ConfirmedFrom` 仅用于首次轮询的下界过滤；之后均以保存的游标作为续传机制。

```csharp
var verifier = new WebhookVerifier(
    Environment.GetEnvironmentVariable("PAYMOS_WEBHOOK_SECRET")!);
var webhook = verifier.ConstructEvent<JsonElement>(signatureHeader, rawRequestBody);
```

请在解析 JSON 之前将原始请求字节原样传入验证器。切勿将 API Secret 暴露到浏览器端或移动端代码中。

三个 `payment_channel.deposit.*` 事件的 `data` 载荷均为完整的 `PaymentChannelDeposit`，直接将其作为泛型类型参数传入即可——沿用上面的 `ConstructEvent<TData>`，无需额外编写反序列化代码：

```csharp
var depositEvent = verifier.ConstructEvent<PaymentChannelDeposit>(signatureHeader, rawRequestBody);
if (depositEvent.EventType == "payment_channel.deposit.confirmed" && depositEvent.Data.IsFinal)
{
    await CreditDepositAsync(depositEvent.Data); // once per Data.Id, shared with the feed
}
```

`EventId` 标识的是单次投递，而非单笔资金入账。Paymos 会为每个订阅了该事件的 Webhook 端点生成各自独立的事件及其专属 `EventId`，同一账单或充值后续触发的每个事件也都有各自的 `EventId`。你可以保存 `EventId` 来跳过重复投递的请求，但资金入账与订单履约必须以业务实体作为唯一键：账单事件对应账单/订单，充值事件对应充值自身的 `Id`，并将该键的写入与订单或余额变更放在同一个数据库事务中。

`confirming` 与 `reorged` 均为提示性事件，且可能乱序到达——同一笔充值的 `confirming` 可能晚于 `confirmed` 到达，`reorged` 也可能被后续的 `confirmed` 覆盖。仅在收到 `payment_channel.deposit.confirmed` 且 `IsFinal` 为 `true` 时执行入账，并禁止提示性事件回退已确认的充值状态。在 `confirming` 阶段提前入账发货，意味着遇到区块重组（reorg）时资金仍可能被回滚。

完整文档：
https://paymos.io/zh-hans/docs/server-sdks

## 401 与 403 是两类截然不同的问题

**401** 表示凭证缺失、格式有误或无法验证——请检查密钥或签名时钟，并立即停止重试。

**403** 表示凭证本身已通过校验，但被其他规则拒绝。它涵盖两种完全不同的场景：

- **当前接口用错了密钥类型** — `payout_key_required`、`payment_key_required`、`forbidden`；
- **密钥本身没问题，但账户或项目状态不允许该操作** — `whitelist_required`、`merchant_suspended`、`widget_inactive`、`terminal_not_enabled`、`not_sandbox`。

客户填入一个尚未加入白名单的提现地址就属于第二种情况：你的 API 凭证没有任何问题，此时把值班工程师叫醒去排查密钥只会南辕北辙。决定如何处理前，务必先根据错误 `code` 分支判断。

403 对应的 `PaymosApiException.Kind` 为 `"permission"`，401 对应的为 `"authentication"`。两者仍是同一个异常类型，仅通过分类字符串区分。
