using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Paymos;

using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contract.json")));
var vectors = contract.RootElement.GetProperty("vectors");
var post = vectors.GetProperty("post_signing");
Equal(post.GetProperty("authorization").GetString(), RequestSigner.AuthorizationHeader(
    Text(post, "api_key"), Text(post, "api_secret"), Text(post, "timestamp"), Text(post, "method"), Text(post, "path"), Text(post, "query"), Text(post, "body")));
// An absent body signs an EMPTY last segment, never sha256(""). This vector is a POST, so an SDK
// that shortcuts on the method ("only GET is empty") fails here.
var emptyBody = vectors.GetProperty("post_empty_body_signing");
Equal(emptyBody.GetProperty("authorization").GetString(), RequestSigner.AuthorizationHeader(
    Text(emptyBody, "api_key"), Text(emptyBody, "api_secret"), Text(emptyBody, "timestamp"), Text(emptyBody, "method"), Text(emptyBody, "path"), Text(emptyBody, "query"), Text(emptyBody, "body")));
var get = vectors.GetProperty("get_query_signing");
Equal(Text(get, "query"), RequestSigner.BuildQuery(new Dictionary<string, object?> { ["status"] = new[] { "paid_over", "paid" }, ["project_id"] = "prj/a", ["limit"] = 50 }));
Equal(Text(get, "query"), RequestSigner.BuildQuery(new InvoiceListOptions(50, Status: [InvoiceStatus.PaidOver, InvoiceStatus.Paid], ProjectId: "prj/a")));
var webhook = vectors.GetProperty("webhook");
var verifier = new WebhookVerifier(Text(webhook, "secret"), TimeSpan.FromSeconds(webhook.GetProperty("tolerance_seconds").GetInt32()));
True(verifier.Verify(Text(webhook, "header"), Encoding.UTF8.GetBytes(Text(webhook, "raw_body")), DateTimeOffset.FromUnixTimeSeconds(webhook.GetProperty("now").GetInt64())));
var typedWebhook = verifier.ConstructEvent<JsonElement>(Text(webhook, "header"), Encoding.UTF8.GetBytes(Text(webhook, "raw_body")), DateTimeOffset.FromUnixTimeSeconds(webhook.GetProperty("now").GetInt64()));
Equal("evt_123", typedWebhook.EventId);
Equal("inv_123", typedWebhook.Data.GetProperty("invoice_id").GetString());
True(!verifier.Verify(Text(webhook, "header") + ",t=" + webhook.GetProperty("timestamp").GetInt64(), Encoding.UTF8.GetBytes(Text(webhook, "raw_body")), DateTimeOffset.FromUnixTimeSeconds(webhook.GetProperty("now").GetInt64())));
TonWebhookTests.Run(vectors.GetProperty("ton_webhooks"));

var handler = new CaptureHandler();
var client = new PaymosClient("pk_test_key", "sk_test_secret", new HttpClient(handler), timeProvider: new FixedTimeProvider());
await client.System.TimeAsync(); await client.Invoices.CreateAsync(new("prj_1", "10.00", "USD", "order_1")); await client.Invoices.GetAsync("inv/1"); await client.Invoices.ListAsync(new(Limit: 1));
await client.Invoices.CancelAsync("inv_1", "reason"); await client.Invoices.ConfirmPaymentAsync("inv_1", "USDT", "tron"); await client.Invoices.SimulatePaymentAsync("inv_1", "paid");
await client.Withdrawals.CreateAsync(new("address", "tron", "USDT", "5.00", "payout_1")); await client.Withdrawals.GetAsync("wdr_1"); await client.Withdrawals.ListAsync(new(Limit: 1));
await client.Withdrawals.CancelAsync("wdr_1", "reason"); await client.Withdrawals.SimulateCompletionAsync("wdr_1"); await client.Balances.GetAsync();
Equal(new[] { "GET /v1/time", "POST /v1/invoices", "GET /v1/invoices/inv%2F1", "GET /v1/invoices?limit=1", "POST /v1/invoices/inv_1/cancel", "POST /v1/invoices/inv_1/confirm-payment", "POST /v1/sandbox/invoices/inv_1/simulate-payment", "POST /v1/withdrawals", "GET /v1/withdrawals/wdr_1", "GET /v1/withdrawals?limit=1", "POST /v1/withdrawals/wdr_1/cancel", "POST /v1/sandbox/withdrawals/wdr_1/simulate-completion", "GET /v1/balances" }, handler.Paths.ToArray());
True(handler.UserAgents.All(x => x == $"paymos-dotnet/{SdkVersion.Value}"));
// C8-07: GET /v1/time must be anonymous (no Authorization or X-Request-Timestamp headers).
True(!handler.HasAuthorization[0]);
True(!handler.HasTimestamp[0]);
True(handler.HasAuthorization.Skip(1).All(x => x));
True(handler.HasTimestamp.Skip(1).All(x => x));

// C8-05: null, empty, or whitespace signature headers fail closed without NullReferenceException.
var nullSigBody = Encoding.UTF8.GetBytes("{}");
var nullSigNow = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000L);
foreach (string? badHeader in new string?[] { null, "", "   " })
{
    True(!verifier.Verify(badHeader, nullSigBody, nullSigNow));
    try { verifier.AssertValid(badHeader, nullSigBody, nullSigNow); throw new Exception("Expected WebhookSignatureException"); }
    catch (WebhookSignatureException) { }
    try { verifier.ConstructEvent(badHeader, nullSigBody, nullSigNow); throw new Exception("Expected WebhookSignatureException"); }
    catch (WebhookSignatureException) { }
    try { verifier.ConstructEvent<JsonElement>(badHeader, nullSigBody, nullSigNow); throw new Exception("Expected WebhookSignatureException"); }
    catch (WebhookSignatureException) { }
}

// C8-03: default HttpClient disables automatic redirects (SocketsHttpHandler.AllowAutoRedirect = false).
{
    var redirectListener = new TcpListener(IPAddress.Loopback, 0);
    redirectListener.Start();
    var redirectPort = ((IPEndPoint)redirectListener.LocalEndpoint).Port;
    var acceptedCount = 0;
    var serverTask = Task.Run(async () =>
    {
        using var socket = await redirectListener.AcceptTcpClientAsync();
        Interlocked.Increment(ref acceptedCount);
        using var stream = socket.GetStream();
        var buffer = new byte[4096];
        _ = await stream.ReadAsync(buffer);
        var responseBytes = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:{redirectPort}/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(responseBytes);
        await stream.FlushAsync();
    });
    try
    {
        using var defaultRedirectClient = new PaymosClient(
            "pk_test_key",
            "sk_test_secret",
            baseUri: new Uri($"http://127.0.0.1:{redirectPort}"),
            timeProvider: new FixedTimeProvider(),
            maxRetries: 0);
        try
        {
            await defaultRedirectClient.Invoices.GetAsync("inv_1");
            throw new Exception("Expected 307 redirect API exception");
        }
        catch (PaymosApiException redirectErr)
        {
            Equal(307, redirectErr.StatusCode);
        }
        await serverTask;
        Equal(1, acceptedCount);
    }
    finally
    {
        redirectListener.Stop();
    }
}

var retryHandler = new SequenceHandler(HttpStatusCode.TooManyRequests, HttpStatusCode.OK);
retryHandler.RetryAfterSeconds = 0;
var retryClient = new PaymosClient("pk", "sk", new HttpClient(retryHandler), timeProvider: new FixedTimeProvider(), baseDelay: TimeSpan.Zero);
await retryClient.Invoices.CreateAsync(new("prj_1", "10.00", "USD", "order_1"));
Equal(2, retryHandler.Attempts);

var unavailableHandler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
var unavailableClient = new PaymosClient("pk", "sk", new HttpClient(unavailableHandler), timeProvider: new FixedTimeProvider(), baseDelay: TimeSpan.Zero);
try { await unavailableClient.Invoices.CreateAsync(new("prj_1", "10.00", "USD", "order_1")); throw new Exception("Expected API error"); }
catch (PaymosApiException error) { Equal("unavailable", error.Kind); Equal(1, unavailableHandler.Attempts); }

var multiProblem = vectors.GetProperty("problem_details").GetProperty("multi");
var problemHandler = new ProblemHandler(HttpStatusCode.BadRequest, multiProblem.GetRawText());
var problemClient = new PaymosClient("pk", "sk", new HttpClient(problemHandler), timeProvider: new FixedTimeProvider(), maxRetries: 0);
try { await problemClient.System.TimeAsync(); throw new Exception("Expected API error"); }
catch (PaymosApiException error)
{
    Equal("about:blank", error.Type);
    Equal("Bad Request", error.Title);
    Equal(400, error.ProblemStatus);
    Equal("Validation failed.", error.Detail);
    Equal("validation_failed", error.Code);
    Equal<string?>(null, error.Field);
    Equal("field_required", error.Errors.Single().Code);
}
// Payment channels. Two paginations live here and they are NOT the same: the channel list is an
// ordinary keyset page whose cursor is null on the last page, while the deposit endpoint is a FEED
// whose cursor is always present — even on an empty page — because feed positions are global and a
// filtered poller still has to advance past the ones it skipped.
var channelHandler = new ScriptedHandler();
var channelClient = new PaymosClient("pk", "sk", new HttpClient(channelHandler), timeProvider: new FixedTimeProvider(), maxRetries: 0);

// 1. Create twice returns the channel both times: 201 new, 200 existing, never an error.
channelHandler.Enqueue(HttpStatusCode.Created, ChannelJson("pc_1", true));
channelHandler.Enqueue(HttpStatusCode.OK, ChannelJson("pc_1", true));
var createdChannel = await channelClient.PaymentChannels.CreateAsync(new("prj_1", "customer-42"));
var replayedChannel = await channelClient.PaymentChannels.CreateAsync(new("prj_1", "customer-42"));
Equal("pc_1", createdChannel.Id); Equal("pc_1", replayedChannel.Id);
Equal("POST /v1/payment-channels", channelHandler.Paths[0]);
using (var createBody = JsonDocument.Parse(channelHandler.Bodies[0]))
{
    Equal("prj_1", createBody.RootElement.GetProperty("project_id").GetString());
    Equal("customer-42", createBody.RootElement.GetProperty("external_id").GetString());
}
// An absent address means "this rail has not provisioned yet"; an absent minimum means "cannot quote
// one right now" — never "no minimum". Both must arrive as null, not as an empty string.
Equal("TRC20", createdChannel.Networks[0].Network);
Equal("1.00", createdChannel.Networks[0].Tokens[0].MinimumDeposit);
Equal<string?>(null, createdChannel.Networks[0].Tokens[1].MinimumDeposit);
Equal<string?>(null, createdChannel.Networks[1].Address);

// 2. Block returns the UPDATED channel — it is not a void call.
channelHandler.Enqueue(HttpStatusCode.OK, ChannelJson("pc_1", false));
var blockedChannel = await channelClient.PaymentChannels.BlockAsync("pc_1");
True(!blockedChannel.IsAcceptingPayments);
Equal("POST /v1/payment-channels/pc_1/block", channelHandler.Paths[^1]);

// 8. Unblock is the mirror of it, and is asserted so it cannot quietly become a no-op.
channelHandler.Enqueue(HttpStatusCode.OK, ChannelJson("pc_1", true));
var unblockedChannel = await channelClient.PaymentChannels.UnblockAsync("pc_1");
True(unblockedChannel.IsAcceptingPayments);
Equal("POST /v1/payment-channels/pc_1/unblock", channelHandler.Paths[^1]);

// 3. An empty feed page still yields a cursor to resume from. This is the test that fails if someone
// modelled the feed on the invoice list, where an empty page means "you are done".
channelHandler.Enqueue(HttpStatusCode.OK, "{\"items\":[],\"next_cursor\":\"cur_2\"}");
var quietFeedPage = await channelClient.PaymentChannelDeposits.ReadAsync();
Equal(0, quietFeedPage.Items.Count); Equal("cur_2", quietFeedPage.NextCursor);
Equal<PaymentChannelDepositFeedBlockage?>(null, quietFeedPage.Blocked);
// ...and the feed has its OWN page type whose cursor is not nullable, so no caller can write
// `if (cursor is null) break` against it. The channel list's cursor is nullable precisely because
// that list does end. Asserted, because sharing one page type is the mistake this prevents.
var nullability = new System.Reflection.NullabilityInfoContext();
Equal(typeof(PaymentChannelDepositFeedPage), typeof(PaymentChannelDepositResource).GetMethod("ReadAsync")!.ReturnType.GetGenericArguments()[0]);
Equal(System.Reflection.NullabilityState.NotNull, nullability.Create(typeof(PaymentChannelDepositFeedPage).GetProperty("NextCursor")!).ReadState);
Equal(System.Reflection.NullabilityState.Nullable, nullability.Create(typeof(Page<PaymentChannel>).GetProperty("NextCursor")!).ReadState);

// 4. A blocked feed page surfaces WHICH deposit and WHY — otherwise a stuck feed is byte-identical
// to a quiet day and a merchant cannot tell "no new payments" from "I am not seeing my money".
channelHandler.Enqueue(HttpStatusCode.OK, "{\"items\":[],\"next_cursor\":\"cur_2\",\"blocked\":{\"deposit_id\":\"pcd_9\",\"reason\":\"not_confirmed\"}}");
var stalledFeedPage = await channelClient.PaymentChannelDeposits.ReadAsync();
Equal("pcd_9", stalledFeedPage.Blocked!.DepositId); Equal("not_confirmed", stalledFeedPage.Blocked.Reason);
Equal("cur_2", stalledFeedPage.NextCursor);

// 5. Every filter reaches the wire in snake_case. The API rejects unknown query fields outright, so a
// camelCase slip is a 400 at a merchant, not a failure in CI.
channelHandler.Enqueue(HttpStatusCode.OK, "{\"items\":[],\"next_cursor\":null}");
await channelClient.PaymentChannels.ListAsync(new(Limit: 2, Cursor: "cur_1", Status: ["blocked", "active"], ExternalId: "customer-42", ProjectId: "prj_1"));
Equal("GET /v1/payment-channels?cursor=cur_1&external_id=customer-42&limit=2&project_id=prj_1&status=active&status=blocked", channelHandler.Paths[^1]);
channelHandler.Enqueue(HttpStatusCode.OK, "{\"items\":[],\"next_cursor\":\"cur_2\"}");
await channelClient.PaymentChannelDeposits.ReadAsync(new(Limit: 2, Cursor: "cur_1", ProjectId: "prj_1", PaymentChannelId: "pc_1", ConfirmedFrom: 1700000000));
Equal("GET /v1/payment-channel-deposits?confirmed_from=1700000000&cursor=cur_1&limit=2&payment_channel_id=pc_1&project_id=prj_1", channelHandler.Paths[^1]);

// 6. Ids are PATH-encoded, not query-encoded: a form encoder would spell the space "+" and leave "/".
channelHandler.Enqueue(HttpStatusCode.OK, ChannelJson("pc_1", true));
await channelClient.PaymentChannels.GetAsync("pc/1 2");
Equal("GET /v1/payment-channels/pc%2F1%202", channelHandler.Paths[^1]);

// 7. Simulate sends the REQUIRED network, and omits stage entirely when unset — not null, not "".
channelHandler.Enqueue(HttpStatusCode.OK, DepositJson());
await channelClient.PaymentChannels.SimulateDepositAsync("pc_1", new("100.00", "USDT", "TRC20"));
Equal("POST /v1/sandbox/payment-channels/pc_1/simulate-deposit", channelHandler.Paths[^1]);
using (var simulateBody = JsonDocument.Parse(channelHandler.Bodies[^1]))
{
    Equal("TRC20", simulateBody.RootElement.GetProperty("network").GetString());
    Equal("100.00", simulateBody.RootElement.GetProperty("amount").GetString());
    True(!simulateBody.RootElement.TryGetProperty("stage", out _));
}
channelHandler.Enqueue(HttpStatusCode.OK, DepositJson());
await channelClient.PaymentChannels.SimulateDepositAsync("pc_1", new("100.00", "USDT", "TRC20", SimulateDepositStage.Confirming));
using (var stagedBody = JsonDocument.Parse(channelHandler.Bodies[^1]))
    Equal("confirming", stagedBody.RootElement.GetProperty("stage").GetString());

// The deposit itself: money is a decimal STRING, timestamps are integers, and absent members are null.
channelHandler.Enqueue(HttpStatusCode.OK, DepositJson());
var deposit = await channelClient.PaymentChannelDeposits.GetAsync("pcd_1");
Equal("GET /v1/payment-channel-deposits/pcd_1", channelHandler.Paths[^1]);
Equal("100.00", deposit.Gross); Equal("1.00", deposit.Fee); Equal("99.00", deposit.Net);
True(deposit.IsFinal); Equal(1700000005L, deposit.ConfirmedAt);
Equal<string?>(null, deposit.ExplorerUrl); Equal<string?>(null, deposit.SourceAddress);
Equal<long?>(null, deposit.FirstIncludedBlockTimestamp);

// 9. The channel LIST iterator terminates on a null cursor. The feed deliberately has no iterator at
// all — a helper that stops on an empty cursor would halt a merchant's reconciliation on the first
// quiet minute — and this asserts that no such helper has been added since.
channelHandler.Enqueue(HttpStatusCode.OK, $"{{\"items\":[{ChannelJson("pc_1", true)}],\"next_cursor\":\"cur_2\"}}");
channelHandler.Enqueue(HttpStatusCode.OK, $"{{\"items\":[{ChannelJson("pc_2", true)}],\"next_cursor\":null}}");
var iteratedChannels = new List<string>();
await foreach (var channel in channelClient.PaymentChannels.IterateAsync())
    iteratedChannels.Add(channel.Id);
Equal(new[] { "pc_1", "pc_2" }, iteratedChannels.ToArray());
Equal(0, channelHandler.Pending);
True(typeof(PaymentChannelDepositResource).GetMethods().All(
    method => !method.ReturnType.Name.StartsWith("IAsyncEnumerable", StringComparison.Ordinal)));

// A payment_channel.deposit.confirmed webhook carries the FULL deposit wire shape as `data` — the
// same shape PaymentChannelDeposits.GetAsync above already decodes — so the existing generic
// ConstructEvent<TData> needs no new decoding code; this proves it through the real verifier
// (HMAC-SHA256 over "{timestamp}.{body}"), not just JsonSerializer.Deserialize. This is a native-TRX
// deposit: it has no contract, no attributable source address, and no minted explorer link, so
// contract_address/source_address/explorer_url/first_included_block_timestamp are ABSENT from the
// JSON — never null — and must decode as null. See the ordering note on PaymentChannelDeposit:
// confirming/reorged are advisory and may arrive out of order; only confirmed+IsFinal may credit.
const string depositWebhookSecret = "whsec_test";
const long depositWebhookTimestamp = 1700000000L;
const string depositWebhookBody =
    "{\"event_id\":\"evt_2\",\"event_type\":\"payment_channel.deposit.confirmed\",\"version\":1," +
    "\"occurred_at\":1700000000,\"data\":{\"id\":\"pcd_9\",\"payment_channel_id\":\"pc_1\"," +
    "\"project_id\":\"prj_1\",\"payment_channel_external_id\":\"customer-42\",\"status\":\"confirmed\"," +
    "\"is_final\":true,\"is_test\":false,\"currency\":\"TRX\",\"network\":\"TRC20\"," +
    "\"chain_id\":728126428,\"gross\":\"100.00\",\"fee\":\"1.00\",\"net\":\"99.00\"," +
    "\"applied_fee_percent\":1,\"customer_fee_percent\":0,\"tx_hash\":\"9a2f1c\"," +
    "\"transfer_id\":\"trf_1\",\"destination_address\":\"TChannelAddress\",\"block_height\":60000000," +
    "\"created_at\":1700000000,\"updated_at\":1700000100,\"confirmed_at\":1700000100}}";
using var depositHmac = new HMACSHA256(Encoding.UTF8.GetBytes(depositWebhookSecret));
var depositSignature = Convert.ToHexString(
    depositHmac.ComputeHash(Encoding.UTF8.GetBytes($"{depositWebhookTimestamp}.{depositWebhookBody}")));
var depositVerifier = new WebhookVerifier(depositWebhookSecret);
True(depositVerifier.Verify(
    $"t={depositWebhookTimestamp},v1={depositSignature}",
    Encoding.UTF8.GetBytes(depositWebhookBody),
    DateTimeOffset.FromUnixTimeSeconds(depositWebhookTimestamp)));
var depositWebhookEvent = depositVerifier.ConstructEvent<PaymentChannelDeposit>(
    $"t={depositWebhookTimestamp},v1={depositSignature}",
    Encoding.UTF8.GetBytes(depositWebhookBody),
    DateTimeOffset.FromUnixTimeSeconds(depositWebhookTimestamp));
Equal("payment_channel.deposit.confirmed", depositWebhookEvent.EventType);
var webhookDeposit = depositWebhookEvent.Data;
Equal("100.00", webhookDeposit.Gross); Equal("1.00", webhookDeposit.Fee); Equal("99.00", webhookDeposit.Net);
True(webhookDeposit.IsFinal);
Equal<string?>(null, webhookDeposit.ContractAddress); Equal<string?>(null, webhookDeposit.SourceAddress);
Equal<string?>(null, webhookDeposit.ExplorerUrl); Equal<long?>(null, webhookDeposit.FirstIncludedBlockTimestamp);

// A10-01: one deadline spans send AND body read. The handler below flushes headers immediately
// and then stalls the body, which is exactly the shape a broken proxy produces. The per-attempt
// linked source must cut the read off at HttpClient.Timeout instead of waiting on the caller's
// optional token forever. The stalled POST additionally proves a timed-out body is an UNKNOWN
// outcome: with retries available it is still sent exactly once.
var stalledGetHandler = new StalledBodyHandler();
var stalledGetClient = new PaymosClient(
    "pk", "sk", new HttpClient(stalledGetHandler) { Timeout = TimeSpan.FromMilliseconds(150) },
    timeProvider: new FixedTimeProvider(), maxRetries: 2);
try { await stalledGetClient.System.TimeAsync(); throw new Exception("Expected stalled body to hit the attempt deadline"); }
catch (OperationCanceledException) { }
Equal(1, stalledGetHandler.Attempts);

var stalledPostHandler = new StalledBodyHandler();
var stalledPostClient = new PaymosClient(
    "pk", "sk", new HttpClient(stalledPostHandler) { Timeout = TimeSpan.FromMilliseconds(150) },
    timeProvider: new FixedTimeProvider(), maxRetries: 2);
try { await stalledPostClient.Invoices.CancelAsync("inv_1", "reason"); throw new Exception("Expected stalled body to hit the attempt deadline"); }
catch (OperationCanceledException) { }
Equal(1, stalledPostHandler.Attempts);

// The caller's own token stays in charge of the same attempt: cancelling it mid-body surfaces as
// OperationCanceledException, not as a silent wait for the 30s attempt deadline.
var callerCancelHandler = new StalledBodyHandler();
var callerCancelClient = new PaymosClient(
    "pk", "sk", new HttpClient(callerCancelHandler) { Timeout = TimeSpan.FromSeconds(30) },
    timeProvider: new FixedTimeProvider(), maxRetries: 0);
using var callerCancelCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
try { await callerCancelClient.System.TimeAsync(callerCancelCts.Token); throw new Exception("Expected caller cancellation to surface"); }
catch (OperationCanceledException) { True(callerCancelCts.IsCancellationRequested); }

// A10-03: a `t=` value that parses as a long but cannot become a DateTimeOffset/Instant must fail
// as a typed webhook error — Verify returns false and AssertValid throws WebhookTimestampException —
// never as an ArgumentOutOfRangeException escaping the public API before the HMAC even runs.
var rangeVerifier = new WebhookVerifier("whsec_test");
var rangeNow = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000L);
var rangeBody = Encoding.UTF8.GetBytes("{}");
True(!rangeVerifier.Verify("t=9223372036854775807,v1=00", rangeBody, rangeNow));
try { rangeVerifier.AssertValid("t=9223372036854775807,v1=00", rangeBody, rangeNow); throw new Exception("Expected typed timestamp range failure"); }
catch (WebhookTimestampException) { }
// Datetime-domain boundary: the last representable second is merely stale (tolerance failure);
// one second past it is out of range. Both are typed failures, both Verify to false.
var maxRepresentable = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
True(!rangeVerifier.Verify($"t={maxRepresentable},v1=00", rangeBody, rangeNow));
try { rangeVerifier.AssertValid($"t={maxRepresentable},v1=00", rangeBody, rangeNow); throw new Exception("Expected tolerance failure at the representable edge"); }
catch (WebhookTimestampException) { }
True(!rangeVerifier.Verify($"t={maxRepresentable + 1},v1=00", rangeBody, rangeNow));
try { rangeVerifier.AssertValid($"t={maxRepresentable + 1},v1=00", rangeBody, rangeNow); throw new Exception("Expected range failure one second past the edge"); }
catch (WebhookTimestampException) { }
True(!rangeVerifier.Verify("t=-1,v1=00", rangeBody, rangeNow));
// An ordinary stale-but-representable timestamp keeps its existing typed failure.
True(!rangeVerifier.Verify("t=1600000000,v1=00", rangeBody, rangeNow));
// A valid timestamp with rotation signatures still succeeds: the second v1 matches.
using (var rotationHmac = new HMACSHA256(Encoding.UTF8.GetBytes("whsec_test")))
{
    var rotationSignature = Convert.ToHexString(rotationHmac.ComputeHash(Encoding.UTF8.GetBytes("1700000000.{}")));
    True(rangeVerifier.Verify(
        $"t=1700000000,v1={new string('0', 64)},v1={rotationSignature}", rangeBody, rangeNow));
}

// A10-04: a problem+json status of the wrong JSON kind (string/null/object/bool) is a malformed
// problem, not a reason to tear up the typed error: the caller still gets the generic
// PaymosApiException with the original HTTP status and raw body, and no invented canonical code.
var stringStatusBody = "{\"type\":\"x\",\"title\":\"x\",\"status\":\"400\",\"detail\":\"x\",\"code\":\"x\"}";
var stringStatusClient = new PaymosClient(
    "pk", "sk", new HttpClient(new ProblemHandler(HttpStatusCode.BadRequest, stringStatusBody)),
    timeProvider: new FixedTimeProvider(), maxRetries: 0);
try { await stringStatusClient.System.TimeAsync(); throw new Exception("Expected API error"); }
catch (PaymosApiException error)
{
    Equal(400, error.StatusCode);
    Equal(stringStatusBody, error.ResponseBody);
    Equal<int?>(null, error.ProblemStatus);
    Equal("", error.Code);
    Equal<string?>(null, error.Type);
    Equal<string?>(null, error.Detail);
    Equal("validation", error.Kind);
}
foreach (var malformedStatusBody in new[]
{
    "{\"type\":\"x\",\"title\":\"x\",\"status\":null,\"detail\":\"x\",\"code\":\"x\"}",
    "{\"type\":\"x\",\"title\":\"x\",\"status\":{},\"detail\":\"x\",\"code\":\"x\"}",
    "{\"type\":\"x\",\"title\":\"x\",\"status\":true,\"detail\":\"x\",\"code\":\"x\"}",
    // A number that no longer fits an int keeps the pre-existing TryGetInt32-false fallback.
    "{\"type\":\"x\",\"title\":\"x\",\"status\":99999999999,\"detail\":\"x\",\"code\":\"x\"}",
    // A well-formed number that disagrees with the HTTP status is not this response's problem.
    "{\"type\":\"x\",\"title\":\"x\",\"status\":401,\"detail\":\"x\",\"code\":\"x\"}",
})
{
    var malformedClient = new PaymosClient(
        "pk", "sk", new HttpClient(new ProblemHandler(HttpStatusCode.BadRequest, malformedStatusBody)),
        timeProvider: new FixedTimeProvider(), maxRetries: 0);
    try { await malformedClient.System.TimeAsync(); throw new Exception("Expected API error"); }
    catch (PaymosApiException error)
    {
        Equal(400, error.StatusCode);
        Equal(malformedStatusBody, error.ResponseBody);
        Equal<int?>(null, error.ProblemStatus);
        Equal("", error.Code);
    }
}

if (await RefundsTests.RunAsync(vectors.GetProperty("refunds")) != 0)
{
    Environment.ExitCode = 1;
    return;
}
if (await DiscoveryAndPayoutControlsTests.RunAsync(vectors) != 0)
{
    Environment.ExitCode = 1;
    return;
}
await InvoiceProductsConformanceAsync(vectors.GetProperty("invoices"));
Console.WriteLine("Paymos .NET conformance: PASS");

static async Task InvoiceProductsConformanceAsync(JsonElement invoices)
{
    // Legacy positional ctor and 7-argument Deconstruct signature stay 100% intact.
    var positional = new CreateInvoiceRequest("prj_1", "30.00", "USD", "order-legacy-1", "TRC20", 2, "cust_1");
    var (dProjectId, dAmount, dCurrency, dExternalOrderId, dNetwork, dFee, dClientId) = positional;
    Equal("prj_1", dProjectId);
    Equal("30.00", dAmount);
    Equal("USD", dCurrency);
    Equal("order-legacy-1", dExternalOrderId);
    Equal("TRC20", dNetwork);
    Equal((byte?)2, dFee);
    Equal("cust_1", dClientId);
    Equal<IReadOnlyList<InvoiceProduct>?>(null, positional.Products);
    Equal(7, typeof(CreateInvoiceRequest).GetConstructors().Single().GetParameters().Length);

    var legacyOrder = new Order { ExternalId = "order_1", Amount = "10.00", Currency = "USD" };
    Equal<IReadOnlyList<InvoiceProduct>?>(null, legacyOrder.Products);

    // Explicit [JsonIgnore(WhenWritingNull)] omits null fields even without global DefaultIgnoreCondition.
    var snakeCaseOnly = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    var minimalOnlyJson = JsonSerializer.Serialize(
        new CreateInvoiceRequest("prj_1", "12.00", "USD", "order-min")
        {
            Products = [new InvoiceProduct { Title = "Priority Support", Quantity = 1, UnitAmount = "12.00" }]
        },
        snakeCaseOnly);
    using (var minimalDoc = JsonDocument.Parse(minimalOnlyJson))
    {
        var item = minimalDoc.RootElement.GetProperty("products")[0];
        True(!item.TryGetProperty("description", out _));
        True(!item.TryGetProperty("image_url", out _));
    }
    using (var legacyOnlyDoc = JsonDocument.Parse(JsonSerializer.Serialize(
        new CreateInvoiceRequest("prj_1", "30.00", "USD", "order-legacy-1"), snakeCaseOnly)))
    {
        True(!legacyOnlyDoc.RootElement.TryGetProperty("products", out _));
    }

    var handler = new ScriptedHandler();
    var client = new PaymosClient("pk_test_key", "sk_test_secret", new HttpClient(handler), timeProvider: new FixedTimeProvider(), maxRetries: 0);

    var single = invoices.GetProperty("create_single_product");
    handler.Enqueue(HttpStatusCode.Created, single.GetProperty("response").GetRawText());
    var singleResult = await client.Invoices.CreateAsync(
        new("prj_1", "47.00", "USD", "order-product-single")
        {
            Products =
            [
                new InvoiceProduct
                {
                    Title = "Studio Pro",
                    Description = "One-month access",
                    Quantity = 2,
                    UnitAmount = "24.50"
                }
            ]
        });
    Equal($"{Text(single, "method")} {Text(single, "path")}", handler.Paths[^1]);
    using (var singleBody = JsonDocument.Parse(handler.Bodies[^1]))
    {
        AssertJsonEqual(single.GetProperty("body"), singleBody.RootElement);
        var product = singleBody.RootElement.GetProperty("products")[0];
        Equal(4, product.EnumerateObject().Count());
        True(!product.TryGetProperty("image_url", out _));
    }
    Equal("inv_prod_1", singleResult.InvoiceId);
    Equal("47.00", singleResult.Order.Amount);
    Equal(1, singleResult.Order.Products!.Count);
    Equal("Studio Pro", singleResult.Order.Products[0].Title);
    Equal("One-month access", singleResult.Order.Products[0].Description);
    Equal(2, singleResult.Order.Products[0].Quantity);
    Equal("24.50", singleResult.Order.Products[0].UnitAmount);

    var multi = invoices.GetProperty("create_multi_product");
    handler.Enqueue(HttpStatusCode.Created, multi.GetProperty("response").GetRawText());
    var multiResult = await client.Invoices.CreateAsync(
        new("prj_1", "59.00", "USD", "order-product-multi")
        {
            Products =
            [
                new InvoiceProduct
                {
                    Title = "Studio Pro",
                    Description = "One-month access",
                    Quantity = 2,
                    UnitAmount = "24.50"
                },
                new InvoiceProduct
                {
                    Title = "Priority Support",
                    Quantity = 1,
                    UnitAmount = "12.00"
                }
            ]
        });
    Equal($"{Text(multi, "method")} {Text(multi, "path")}", handler.Paths[^1]);
    using (var multiBody = JsonDocument.Parse(handler.Bodies[^1]))
    {
        AssertJsonEqual(multi.GetProperty("body"), multiBody.RootElement);
        var secondWire = multiBody.RootElement.GetProperty("products")[1];
        True(!secondWire.TryGetProperty("description", out _));
        True(!secondWire.TryGetProperty("image_url", out _));
    }
    Equal("inv_prod_2", multiResult.InvoiceId);
    Equal("59.00", multiResult.Order.Amount);
    Equal(2, multiResult.Order.Products!.Count);
    Equal("Priority Support", multiResult.Order.Products[1].Title);
    Equal<string?>(null, multiResult.Order.Products[1].Description);
    Equal(1, multiResult.Order.Products[1].Quantity);
    Equal("12.00", multiResult.Order.Products[1].UnitAmount);

    var legacy = invoices.GetProperty("legacy_without_products");
    handler.Enqueue(HttpStatusCode.Created, legacy.GetProperty("response").GetRawText());
    var legacyResult = await client.Invoices.CreateAsync(new("prj_1", "30.00", "USD", "order-legacy-1"));
    using (var legacyBody = JsonDocument.Parse(handler.Bodies[^1]))
    {
        AssertJsonEqual(legacy.GetProperty("body"), legacyBody.RootElement);
        True(!legacyBody.RootElement.TryGetProperty("products", out _));
    }
    Equal("30.00", legacyResult.Order.Amount);
    Equal<IReadOnlyList<InvoiceProduct>?>(null, legacyResult.Order.Products);

    var nullProducts = invoices.GetProperty("null_products");
    var nullResponseRaw = nullProducts.GetProperty("response").GetRawText();
    handler.Enqueue(HttpStatusCode.OK, nullResponseRaw);
    var nullResult = await client.Invoices.GetAsync("inv_null_1");
    Equal<IReadOnlyList<InvoiceProduct>?>(null, nullResult.Order.Products);

    var explicitNullResponseRaw = nullResponseRaw.Replace("\"currency\":\"USD\"", "\"currency\":\"USD\",\"products\":null");
    handler.Enqueue(HttpStatusCode.OK, explicitNullResponseRaw);
    var explicitNullResult = await client.Invoices.GetAsync("inv_null_1");
    Equal<IReadOnlyList<InvoiceProduct>?>(null, explicitNullResult.Order.Products);

    // Deprecated v1.5.0 ImageUrl stays source-compatible, never serializes on wire, and reads legacy payloads cleanly.
    var legacyCallerProduct = new InvoiceProduct
    {
        Title = "Studio Pro",
        Description = "One-month access",
        ImageUrl = "https://cdn.example/retired.png",
        Quantity = 2,
        UnitAmount = "24.50"
    };
    Equal("https://cdn.example/retired.png", legacyCallerProduct.ImageUrl);
    using (var bareDoc = JsonDocument.Parse(JsonSerializer.Serialize(legacyCallerProduct, snakeCaseOnly)))
    {
        True(!bareDoc.RootElement.TryGetProperty("image_url", out _));
        Equal(4, bareDoc.RootElement.EnumerateObject().Count());
    }
    var legacyNullImageProduct = new InvoiceProduct
    {
        Title = "Priority Support",
        ImageUrl = null,
        Quantity = 1,
        UnitAmount = "12.00"
    };
    using (var bareNullDoc = JsonDocument.Parse(JsonSerializer.Serialize(legacyNullImageProduct, snakeCaseOnly)))
    {
        True(!bareNullDoc.RootElement.TryGetProperty("image_url", out _));
        True(!bareNullDoc.RootElement.TryGetProperty("description", out _));
    }

    handler.Enqueue(HttpStatusCode.Created, single.GetProperty("response").GetRawText());
    await client.Invoices.CreateAsync(
        new("prj_1", "47.00", "USD", "order-product-single")
        {
            Products = [legacyCallerProduct]
        });
    using (var legacyImageWire = JsonDocument.Parse(handler.Bodies[^1]))
    {
        AssertJsonEqual(single.GetProperty("body"), legacyImageWire.RootElement);
        True(!legacyImageWire.RootElement.GetProperty("products")[0].TryGetProperty("image_url", out _));
    }

    var decodedHistorical = JsonSerializer.Deserialize<InvoiceProduct>(
        """{"title":"Studio Pro","description":"One-month access","image_url":"https://cdn.example/historical.png","quantity":2,"unit_amount":"24.50","future_field":123}""",
        snakeCaseOnly);
    Equal("https://cdn.example/historical.png", decodedHistorical!.ImageUrl);
    Equal("Studio Pro", decodedHistorical.Title);

    var decodedNullImage = JsonSerializer.Deserialize<InvoiceProduct>(
        """{"title":"Priority Support","image_url":null,"quantity":1,"unit_amount":"12.00"}""",
        snakeCaseOnly);
    Equal<string?>(null, decodedNullImage!.ImageUrl);
    Equal("Priority Support", decodedNullImage.Title);
}

static void AssertJsonEqual(JsonElement expected, JsonElement actual)
{
    if (!JsonDeepEquals(expected, actual))
        throw new Exception($"JSON mismatch.\nExpected: {expected.GetRawText()}\nActual:   {actual.GetRawText()}");
}

static bool JsonDeepEquals(JsonElement expected, JsonElement actual)
{
    if (expected.ValueKind != actual.ValueKind)
        return false;
    switch (expected.ValueKind)
    {
        case JsonValueKind.Object:
        {
            var expectedProps = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
            var actualProps = actual.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
            if (expectedProps.Count != actualProps.Count)
                return false;
            foreach (var (name, value) in expectedProps)
            {
                if (!actualProps.TryGetValue(name, out var other) || !JsonDeepEquals(value, other))
                    return false;
            }
            return true;
        }
        case JsonValueKind.Array:
            return expected.GetArrayLength() == actual.GetArrayLength() &&
                expected.EnumerateArray().Zip(actual.EnumerateArray(), JsonDeepEquals).All(x => x);
        case JsonValueKind.String:
            return string.Equals(expected.GetString(), actual.GetString(), StringComparison.Ordinal);
        case JsonValueKind.Number:
            return string.Equals(expected.GetRawText(), actual.GetRawText(), StringComparison.Ordinal);
        default:
            return true;
    }
}

static string Text(JsonElement value, string name) => value.GetProperty(name).GetString()!;
static string ChannelJson(string id, bool acceptingPayments) =>
    $"{{\"id\":\"{id}\",\"project_id\":\"prj_1\",\"external_id\":\"customer-42\"," +
    $"\"status\":\"{(acceptingPayments ? "active" : "blocked")}\",\"is_accepting_payments\":{(acceptingPayments ? "true" : "false")}," +
    "\"is_fully_provisioned\":true,\"is_test\":true,\"applied_fee_percent\":1.5,\"customer_fee_percent\":0," +
    "\"networks\":[{\"network\":\"TRC20\",\"status\":\"active\",\"address\":\"TWd4Wr\",\"tokens\":[{\"symbol\":\"USDT\",\"minimum_deposit\":\"1.00\"},{\"symbol\":\"USDC\"}]}," +
    "{\"network\":\"BEP20\",\"status\":\"provisioning\",\"tokens\":[]}]," +
    "\"created_at\":1700000000,\"updated_at\":1700000000}";
// invoice-late-payment wire contract (late-26): Invoice decodes paid_late_at (Unix seconds | null |
// absent legacy) through the PUBLIC client path, beside an unchanged terminal status and payment.paid.
{
    const string MarkedJson = "{\"invoice_id\":\"inv_1\",\"project_id\":\"prj_1\",\"status\":\"expired\",\"is_final\":true,\"is_test\":false,\"payment_url\":\"https://pay.test/inv_1\",\"order\":{\"external_id\":\"order_1\",\"amount\":\"100.00\",\"currency\":\"USD\"},\"payment\":{\"currency\":\"USDT\",\"network\":\"tron\",\"chain_id\":728126428,\"expected\":\"100.00\",\"paid\":\"60.00\"},\"created_at\":1700000000,\"updated_at\":1700003600,\"expires_at\":1700003600,\"completed_at\":1700003600,\"paid_late_at\":1700007200}";

    Invoice LateInvoice(string json) { var late = new PaymosClient("pk", "sk", new HttpClient(new FixedJsonHandler(json)), timeProvider: new FixedTimeProvider()); return late.Invoices.GetAsync("inv_1").GetAwaiter().GetResult(); }

    var marked = LateInvoice(MarkedJson);
    Equal(marked.Status, InvoiceStatus.Expired);
    Equal(marked.IsFinal, true);
    Equal(marked.PaidLateAt, 1700007200L);
    Equal(marked.Payment!.Paid, "60.00");

    var nullMarked = LateInvoice(MarkedJson.Replace("\"paid_late_at\":1700007200", "\"paid_late_at\":null"));
    Equal((long?)nullMarked.PaidLateAt!, null);

    var legacy = LateInvoice(MarkedJson.Replace(",\"paid_late_at\":1700007200", ""));
    Equal((long?)legacy.PaidLateAt!, null);
    Equal(legacy.Status, InvoiceStatus.Expired);

    try { LateInvoice("{}"); throw new Exception("Expected required-field rejection"); } catch (Exception ex) { True(ex.Message.Length > 0); }
}

static string DepositJson() =>
    "{\"id\":\"pcd_1\",\"payment_channel_id\":\"pc_1\",\"project_id\":\"prj_1\",\"payment_channel_external_id\":\"customer-42\"," +
    "\"status\":\"confirmed\",\"is_final\":true,\"is_test\":true,\"currency\":\"USDT\",\"network\":\"TRC20\",\"chain_id\":728126428," +
    "\"gross\":\"100.00\",\"fee\":\"1.00\",\"net\":\"99.00\",\"applied_fee_percent\":1.0,\"customer_fee_percent\":0," +
    "\"tx_hash\":\"9f1c\",\"transfer_id\":\"trf_1\",\"destination_address\":\"TWd4Wr\",\"block_height\":64000000," +
    "\"created_at\":1700000000,\"updated_at\":1700000005,\"confirmed_at\":1700000005}";
static void Equal<T>(T expected, T actual) { if (expected is Array expectedArray && actual is Array actualArray) { if (!expectedArray.Cast<object?>().SequenceEqual(actualArray.Cast<object?>())) throw new Exception("Sequences differ"); return; } if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}"); }
static void True(bool value) { if (!value) throw new Exception("Expected true"); }
sealed class FixedTimeProvider : TimeProvider { public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1700000000); }
sealed class FixedJsonHandler(string json) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
}
sealed class CaptureHandler : HttpMessageHandler
{
    public List<string> Paths { get; } = []; public List<string> UserAgents { get; } = [];
    public List<bool> HasAuthorization { get; } = []; public List<bool> HasTimestamp { get; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Paths.Add($"{request.Method.Method} {request.RequestUri!.PathAndQuery}");
        UserAgents.Add(request.Headers.UserAgent.ToString());
        HasAuthorization.Add(request.Headers.Contains("Authorization"));
        HasTimestamp.Add(request.Headers.Contains("X-Request-Timestamp"));
        var path = request.RequestUri.AbsolutePath;
        var body = path switch
        {
            "/v1/time" => "{\"server_time\":1700000000}",
            "/v1/balances" => "[]",
            "/v1/invoices" when request.Method == HttpMethod.Get => "{\"items\":[],\"next_cursor\":null}",
            "/v1/withdrawals" when request.Method == HttpMethod.Get => "{\"items\":[],\"next_cursor\":null}",
            _ when path.Contains("invoice", StringComparison.Ordinal) => "{\"invoice_id\":\"inv_1\",\"project_id\":\"prj_1\",\"status\":\"awaiting_payment\",\"is_final\":false,\"is_test\":true,\"payment_url\":\"https://pay.paymos.io/i/inv_1\",\"order\":{\"external_id\":\"order_1\",\"amount\":\"10.00\",\"currency\":\"USD\"},\"created_at\":1700000000,\"updated_at\":1700000000}",
            _ => "{\"withdrawal_id\":\"wdr_1\",\"external_order_id\":\"payout_1\",\"status\":\"created\",\"is_final\":false,\"is_test\":true,\"amount\":\"5.00\",\"currency\":\"USDT\",\"network\":\"tron\",\"destination_address\":\"address\",\"created_at\":1700000000}"
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
{
    public int Attempts { get; private set; }
    public int? RetryAfterSeconds { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { var status = statuses[Math.Min(Attempts, statuses.Length - 1)]; Attempts++; var response = new HttpResponseMessage(status) { Content = new StringContent(status is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices ? "{\"invoice_id\":\"inv_1\",\"project_id\":\"prj_1\",\"status\":\"awaiting_payment\",\"is_final\":false,\"is_test\":true,\"payment_url\":\"https://pay.paymos.io/i/inv_1\",\"order\":{\"external_id\":\"order_1\",\"amount\":\"10.00\",\"currency\":\"USD\"},\"created_at\":1700000000,\"updated_at\":1700000000}" : $"{{\"type\":\"about:blank\",\"title\":\"{status}\",\"status\":{(int)status},\"detail\":\"retry later\",\"code\":\"{(status == HttpStatusCode.ServiceUnavailable ? "unavailable" : "rate_limited")}\"}}") }; if (RetryAfterSeconds is { } seconds) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds)); return Task.FromResult(response); }
}
sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> responses = new();
    public List<string> Paths { get; } = []; public List<string> Bodies { get; } = [];
    public int Pending => responses.Count;
    public void Enqueue(HttpStatusCode status, string body) => responses.Enqueue((status, body));
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Paths.Add($"{request.Method.Method} {request.RequestUri!.PathAndQuery}");
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
        if (responses.Count == 0) throw new Exception($"No stubbed response for {Paths[^1]}");
        var (status, body) = responses.Dequeue();
        return new HttpResponseMessage(status) { Content = new StringContent(body) };
    }
}
sealed class ProblemHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
}
// A10-01 fixture: headers arrive immediately, the body never does. The attempt token captured by
// the handler is what a real transport would use to abort the response stream, so the stall ends
// only when the client's per-attempt deadline (or the caller) cancels it.
sealed class StalledBodyHandler : HttpMessageHandler
{
    public int Attempts { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Attempts++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StalledContent(ct) });
    }
}
sealed class StalledContent(CancellationToken ct) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, ct);

    protected override async Task SerializeToStreamAsync(
        Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(30), linked.Token);
        await stream.WriteAsync(Encoding.UTF8.GetBytes("[]"), linked.Token);
    }
    protected override bool TryComputeLength(out long length) { length = 2; return true; }
}
