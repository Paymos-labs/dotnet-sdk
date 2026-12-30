using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Paymos;

internal static class DiscoveryAndPayoutControlsTests
{
    public static async Task<int> RunAsync(JsonElement vectors)
    {
        var cases = new (string Name, Func<Task> Run)[]
        {
            ("catalog is anonymous and forward-compatible", () => CatalogAsync(vectors)),
            ("rates signs sorted repeatable query filters", () => RatesAsync(vectors)),
            ("project payment methods encodes id and decodes fields", () => ProjectPaymentMethodsAsync(vectors)),
            ("withdrawal options decodes available paused and limits", () => WithdrawalOptionsAsync(vectors)),
            ("withdrawal estimate serializes optional fields and blockers", () => WithdrawalEstimateAsync(vectors)),
            ("create withdrawal serializes optional max_fee", () => CreateWithdrawalMaxFeeAsync(vectors)),
            ("withdrawal list decodes optional tx_hash and explorer_url", WithdrawalListChainFieldsAsync),
            ("problem details decodes fee and idempotency extensions", () => ProblemDetailsExtensionsAsync(vectors)),
            ("base URI enforces canonical origin and rejects userinfo, path, query, fragment, and percent", () => { BaseUriValidation(); return Task.CompletedTask; })
        };
        var failed = 0;
        foreach (var (name, run) in cases)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS discovery: {name}");
            }
            catch (Exception error)
            {
                failed++;
                Console.WriteLine($"FAIL discovery: {name}: {error}");
            }
        }
        Console.WriteLine($"Paymos .NET discovery: {cases.Length - failed} passed, {failed} failed");
        return failed;
    }

    private static async Task CatalogAsync(JsonElement vectors)
    {
        var vector = vectors.GetProperty("catalog").GetProperty("get");
        var futureCatalog = """
            {
              "min_invoice_usd": "1.00",
              "max_invoice_usd": "1000000.00",
              "fiat_currencies": ["USD", "EUR"],
              "items": [
                {
                  "currency": "NATIVE",
                  "network": "FUTURE_L3",
                  "chain_id": 999999,
                  "token_decimals": 18,
                  "withdrawal_amount_precision": 18,
                  "contract_address": null,
                  "deposit_status": "maintenance_v2",
                  "withdrawal_status": "deprecated_v2",
                  "min_deposit": null,
                  "min_withdrawal": null
                }
              ]
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(200, vector.GetProperty("response").GetRawText(), expectAuthenticated: false);
        handler.Enqueue(200, futureCatalog, expectAuthenticated: false);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var catalog = await client.Catalog.GetAsync();
        Equal("GET /v1/catalog", handler.Paths[0]);
        Equal("1.00", catalog.MinInvoiceUsd);
        Equal("1000000.00", catalog.MaxInvoiceUsd);
        Equal(new[] { "USD", "EUR" }, catalog.FiatCurrencies.ToArray());
        Equal(1, catalog.Items.Count);
        var item = catalog.Items[0];
        Equal("USDT", item.Currency);
        Equal("TRC20", item.Network);
        Equal(728126428L, item.ChainId);
        Equal(6, item.TokenDecimals);
        Equal(6, item.WithdrawalAmountPrecision);
        Equal("TR7NHqjeKQxGTCi8q8ZY4pL8otSzgjLj6t", item.ContractAddress);
        Equal("available", item.DepositStatus);
        Equal("available", item.WithdrawalStatus);
        Equal("1", item.MinDeposit);
        Equal("1", item.MinWithdrawal);

        var future = await client.Catalog.GetAsync();
        Equal("GET /v1/catalog", handler.Paths[1]);
        Equal("FUTURE_L3", future.Items[0].Network);
        Equal("maintenance_v2", future.Items[0].DepositStatus);
        Equal("deprecated_v2", future.Items[0].WithdrawalStatus);
        Equal<string?>(null, future.Items[0].ContractAddress);
        Equal<string?>(null, future.Items[0].MinDeposit);
        Equal<string?>(null, future.Items[0].MinWithdrawal);
        handler.Complete(2);
    }

    private static async Task RatesAsync(JsonElement vectors)
    {
        var vector = vectors.GetProperty("rates").GetProperty("get");
        var responseJson = vector.GetProperty("response").GetRawText();
        using var handler = new StubHandler();
        handler.Enqueue(200, responseJson);
        handler.Enqueue(200, responseJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var unfiltered = await client.Rates.GetAsync();
        Equal("GET /v1/rates", handler.Paths[0]);
        Equal(1, unfiltered.Items.Count);
        Equal("USDT", unfiltered.Items[0].Currency);
        Equal("USD", unfiltered.Items[0].Fiat);
        Equal("1", unfiltered.Items[0].Rate);
        Equal(1766700000L, unfiltered.Items[0].AsOf);

        var filtered = await client.Rates.GetAsync(new RatesOptions(
            Currency: ["USDT", "USDC"],
            Fiat: ["USD", "EUR"]));
        Equal("GET /v1/rates?currency=USDC&currency=USDT&fiat=EUR&fiat=USD", handler.Paths[1]);
        Equal("1", filtered.Items[0].Rate);
        handler.Complete(2);
    }

    private static async Task ProjectPaymentMethodsAsync(JsonElement vectors)
    {
        var vector = vectors.GetProperty("projects").GetProperty("payment_methods");
        var futureJson = """
            {
              "project_id": "prj/1 a",
              "is_test": true,
              "min_invoice_usd": "2.00",
              "max_invoice_usd": "5000.00",
              "max_deposit_usd": null,
              "customer_fee_percent": 50,
              "payment_window_seconds": 3600,
              "fiat_currencies": ["USD"],
              "items": [
                {
                  "currency": "TON",
                  "network": "FUTURE_TON_V2",
                  "chain_id": -239,
                  "token_decimals": 9,
                  "contract_address": null,
                  "status": "scheduled_pause",
                  "min_deposit": null
                }
              ]
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(200, vector.GetProperty("response").GetRawText());
        handler.Enqueue(200, futureJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var methods = await client.Projects.PaymentMethodsAsync("prj_1");
        Equal("GET /v1/projects/prj_1/payment-methods", handler.Paths[0]);
        Equal("prj_1", methods.ProjectId);
        True(!methods.IsTest);
        Equal("1.00", methods.MinInvoiceUsd);
        Equal("1000000.00", methods.MaxInvoiceUsd);
        Equal("50000.00", methods.MaxDepositUsd);
        Equal((byte)0, methods.CustomerFeePercent);
        Equal(1800, methods.PaymentWindowSeconds);
        Equal(new[] { "USD", "EUR" }, methods.FiatCurrencies.ToArray());
        Equal("USDT", methods.Items[0].Currency);
        Equal("TRC20", methods.Items[0].Network);
        Equal(728126428L, methods.Items[0].ChainId);
        Equal(6, methods.Items[0].TokenDecimals);
        Equal("TR7NHqjeKQxGTCi8q8ZY4pL8otSzgjLj6t", methods.Items[0].ContractAddress);
        Equal("available", methods.Items[0].Status);
        Equal("1", methods.Items[0].MinDeposit);

        var encoded = await client.Projects.PaymentMethodsAsync("prj/1 a");
        Equal("GET /v1/projects/prj%2F1%20a/payment-methods", handler.Paths[1]);
        Equal<string?>(null, encoded.MaxDepositUsd);
        Equal((byte)50, encoded.CustomerFeePercent);
        Equal(3600, encoded.PaymentWindowSeconds);
        Equal("FUTURE_TON_V2", encoded.Items[0].Network);
        Equal("scheduled_pause", encoded.Items[0].Status);
        Equal<string?>(null, encoded.Items[0].ContractAddress);
        Equal<string?>(null, encoded.Items[0].MinDeposit);

        await ThrowsAsync<ArgumentException>(() => client.Projects.PaymentMethodsAsync(" "));
        handler.Complete(2);
    }

    private static async Task WithdrawalOptionsAsync(JsonElement vectors)
    {
        var vector = vectors.GetProperty("withdrawals").GetProperty("options");
        var pausedJson = """
            {
              "is_test": true,
              "items": [
                {
                  "currency": "USDT",
                  "network": "FUTURE_CHAIN",
                  "chain_id": 777777,
                  "token_decimals": 18,
                  "withdrawal_amount_precision": 6,
                  "status": "paused_v2"
                }
              ],
              "limits": {
                "max_amount_usd": null,
                "max_active": null,
                "free_slots": null,
                "whitelist_required": true
              }
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(200, vector.GetProperty("response").GetRawText());
        handler.Enqueue(200, pausedJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var options = await client.Withdrawals.OptionsAsync();
        Equal("GET /v1/withdrawals/options", handler.Paths[0]);
        True(!options.IsTest);
        Equal(1, options.Items.Count);
        var item = options.Items[0];
        Equal("USDT", item.Currency);
        Equal("TRC20", item.Network);
        Equal(728126428L, item.ChainId);
        Equal(6, item.TokenDecimals);
        Equal(6, item.WithdrawalAmountPrecision);
        Equal("available", item.Status);
        Equal("1", item.MinAmount);
        Equal("0.85", item.Fee);
        Equal("1.7", item.ColdDestinationFee);
        Equal("50000.00", options.Limits.MaxAmountUsd);
        Equal<int?>(20, options.Limits.MaxActive);
        Equal<int?>(19, options.Limits.FreeSlots);
        True(!options.Limits.WhitelistRequired);

        var paused = await client.Withdrawals.OptionsAsync();
        Equal("GET /v1/withdrawals/options", handler.Paths[1]);
        True(paused.IsTest);
        Equal("FUTURE_CHAIN", paused.Items[0].Network);
        Equal("paused_v2", paused.Items[0].Status);
        Equal<string?>(null, paused.Items[0].MinAmount);
        Equal<string?>(null, paused.Items[0].Fee);
        Equal<string?>(null, paused.Items[0].ColdDestinationFee);
        Equal<string?>(null, paused.Limits.MaxAmountUsd);
        Equal<int?>(null, paused.Limits.MaxActive);
        Equal<int?>(null, paused.Limits.FreeSlots);
        True(paused.Limits.WhitelistRequired);
        handler.Complete(2);
    }

    private static async Task WithdrawalEstimateAsync(JsonElement vectors)
    {
        var vector = vectors.GetProperty("withdrawals").GetProperty("estimate");
        var blockedJson = """
            {
              "currency": "USDT",
              "network": "FUTURE_NET",
              "token_decimals": 18,
              "withdrawal_amount_precision": 6,
              "min_amount": "0.000001",
              "fee": "0.5",
              "cold_destination_fee": null,
              "destination_state": "future_probe_state",
              "priced_blind": true,
              "binding": false,
              "estimated_at": 1766700001,
              "amount": null,
              "recipient_amount": null,
              "total_debit": null,
              "available_balance": "10.000001",
              "sufficient_balance": null,
              "blockers": ["whitelist_required", "future_policy_blocker"]
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(200, vector.GetProperty("response").GetRawText());
        handler.Enqueue(200, blockedJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var full = await client.Withdrawals.EstimateAsync(new EstimateWithdrawalRequest(
            "USDT",
            "TRC20",
            "TF5sU8ARfUXFwxrdHoQbnU8iEtmkuG8Mpk",
            "10"));
        Equal("POST /v1/withdrawals/estimate", handler.Paths[0]);
        using (var bodyDoc = JsonDocument.Parse(handler.Bodies[0]))
        {
            Equal("USDT", bodyDoc.RootElement.GetProperty("currency").GetString());
            Equal("TRC20", bodyDoc.RootElement.GetProperty("network").GetString());
            Equal("TF5sU8ARfUXFwxrdHoQbnU8iEtmkuG8Mpk", bodyDoc.RootElement.GetProperty("destination_address").GetString());
            Equal("10", bodyDoc.RootElement.GetProperty("amount").GetString());
        }
        Equal("USDT", full.Currency);
        Equal("TRC20", full.Network);
        Equal(6, full.TokenDecimals);
        Equal(6, full.WithdrawalAmountPrecision);
        Equal("1", full.MinAmount);
        Equal("1.7", full.Fee);
        Equal("1.7", full.ColdDestinationFee);
        Equal("cold", full.DestinationState);
        True(!full.PricedBlind);
        True(!full.Binding);
        Equal(1766700000L, full.EstimatedAt);
        Equal("10", full.Amount);
        Equal("10", full.RecipientAmount);
        Equal("11.7", full.TotalDebit);
        Equal("240.5", full.AvailableBalance);
        Equal<bool?>(true, full.SufficientBalance);
        Equal(0, full.Blockers.Count);

        var minimal = await client.Withdrawals.EstimateAsync(new EstimateWithdrawalRequest("USDT", "FUTURE_NET"));
        Equal("POST /v1/withdrawals/estimate", handler.Paths[1]);
        using (var minimalDoc = JsonDocument.Parse(handler.Bodies[1]))
        {
            Equal(2, minimalDoc.RootElement.EnumerateObject().Count());
            True(!minimalDoc.RootElement.TryGetProperty("destination_address", out _));
            True(!minimalDoc.RootElement.TryGetProperty("amount", out _));
        }
        Equal("future_probe_state", minimal.DestinationState);
        True(minimal.PricedBlind);
        Equal<string?>(null, minimal.Amount);
        Equal<string?>(null, minimal.RecipientAmount);
        Equal<string?>(null, minimal.TotalDebit);
        Equal<bool?>(null, minimal.SufficientBalance);
        Equal(new[] { "whitelist_required", "future_policy_blocker" }, minimal.Blockers.ToArray());

        await ThrowsAsync<ArgumentException>(() => client.Withdrawals.EstimateAsync(new EstimateWithdrawalRequest(" ", "TRC20")));
        handler.Complete(2);
    }

    private static async Task CreateWithdrawalMaxFeeAsync(JsonElement vectors)
    {
        var controls = vectors.GetProperty("withdrawals").GetProperty("create_controls");
        var withdrawalJson = """
            {
              "withdrawal_id": "wdr_1",
              "external_order_id": "payout-order-1",
              "status": "created",
              "is_final": false,
              "is_test": true,
              "amount": "10",
              "fee": "0.85",
              "currency": "USDT",
              "network": "TRC20",
              "destination_address": "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
              "created_at": 1700000000
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(201, withdrawalJson);
        handler.Enqueue(201, withdrawalJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        await client.Withdrawals.CreateAsync(new CreateWithdrawalRequest(
            "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
            "TRC20",
            "USDT",
            "10",
            "payout-order-1",
            MaxFee: "1.00"));
        using (var withFee = JsonDocument.Parse(handler.Bodies[0]))
        {
            Equal(controls.GetProperty("body").GetProperty("max_fee").GetString(),
                withFee.RootElement.GetProperty("max_fee").GetString());
        }

        await client.Withdrawals.CreateAsync(new CreateWithdrawalRequest(
            "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
            "TRC20",
            "USDT",
            "10",
            "payout-order-2"));
        using (var withoutFee = JsonDocument.Parse(handler.Bodies[1]))
            True(!withoutFee.RootElement.TryGetProperty("max_fee", out _));

        // Standalone snake-case serializer without global WhenWritingNull also omits null max_fee.
        var snakeCaseOnly = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var raw = JsonSerializer.Serialize(
            new CreateWithdrawalRequest("TLa", "TRC20", "USDT", "10", "payout-order-3"),
            snakeCaseOnly);
        using (var bareDoc = JsonDocument.Parse(raw))
            True(!bareDoc.RootElement.TryGetProperty("max_fee", out _));

        handler.Complete(2);
    }

    private static async Task WithdrawalListChainFieldsAsync()
    {
        var pageJson = """
            {
              "items": [
                {
                  "withdrawal_id": "wdr_done",
                  "external_order_id": "ord_1",
                  "status": "completed",
                  "is_final": true,
                  "is_test": false,
                  "amount": "10.00",
                  "fee": "0.85",
                  "currency": "USDT",
                  "network": "TRC20",
                  "destination_address": "TLa2f6VPqDgRE67v1736s7bJ8Ray5wYjU7",
                  "tx_hash": "0xabc123",
                  "explorer_url": "https://tronscan.org/#/transaction/0xabc123",
                  "created_at": 1700000000,
                  "completed_at": 1700000050
                },
                {
                  "withdrawal_id": "wdr_pending",
                  "external_order_id": "ord_2",
                  "status": "created",
                  "is_final": false,
                  "is_test": false,
                  "amount": "20.00",
                  "currency": "USDT",
                  "network": "BEP20",
                  "destination_address": "0x1234",
                  "created_at": 1700000010
                }
              ],
              "next_cursor": null
            }
            """;
        using var handler = new StubHandler();
        handler.Enqueue(200, pageJson);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var page = await client.Withdrawals.ListAsync();
        Equal(2, page.Items.Count);
        Equal("0xabc123", page.Items[0].TxHash);
        Equal("https://tronscan.org/#/transaction/0xabc123", page.Items[0].ExplorerUrl);
        Equal<string?>(null, page.Items[1].TxHash);
        Equal<string?>(null, page.Items[1].ExplorerUrl);
        handler.Complete(1);
    }

    private static async Task ProblemDetailsExtensionsAsync(JsonElement vectors)
    {
        var problems = vectors.GetProperty("problem_details");
        var feeExceeded = problems.GetProperty("withdrawal_fee_exceeded");
        var conflict = problems.GetProperty("withdrawal_idempotency_conflict");
        var malformed = """{"type":"about:blank","title":"Conflict","status":400,"detail":"mismatch","code":"x","actual_fee":"1.7"}""";

        using var handler = new StubHandler();
        handler.Enqueue(409, feeExceeded.GetRawText());
        handler.Enqueue(409, conflict.GetRawText());
        handler.Enqueue(409, malformed);
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var feeError = await ThrowsAsync<PaymosApiException>(() => client.Withdrawals.CreateAsync(
            new CreateWithdrawalRequest("TLa", "TRC20", "USDT", "10", "ord_1", "1.0")));
        Equal(409, feeError.StatusCode);
        Equal("conflict", feeError.Kind);
        Equal("withdrawal_fee_exceeded", feeError.Code);
        Equal("1.7", feeError.ActualFee);
        Equal("1.0", feeError.MaxFee);
        Equal<string?>(null, feeError.ExistingWithdrawalId);
        Equal(Array.Empty<string>(), feeError.ConflictingFields.ToArray());

        var conflictError = await ThrowsAsync<PaymosApiException>(() => client.Withdrawals.CreateAsync(
            new CreateWithdrawalRequest("TLa", "TRC20", "USDT", "10", "ord_1")));
        Equal(409, conflictError.StatusCode);
        Equal("conflict", conflictError.Kind);
        Equal("withdrawal_idempotency_conflict", conflictError.Code);
        Equal("wdr_74BPZFhr9qy9Uz2fbRkdJX", conflictError.ExistingWithdrawalId);
        Equal(new[] { "amount", "network" }, conflictError.ConflictingFields.ToArray());
        Equal<string?>(null, conflictError.ActualFee);
        Equal<string?>(null, conflictError.MaxFee);

        var malformedError = await ThrowsAsync<PaymosApiException>(() => client.Withdrawals.OptionsAsync());
        Equal("", malformedError.Code);
        Equal<string?>(null, malformedError.ActualFee);
        Equal<string?>(null, malformedError.MaxFee);
        Equal<string?>(null, malformedError.ExistingWithdrawalId);
        Equal(Array.Empty<string>(), malformedError.ConflictingFields.ToArray());
        handler.Complete(3);
    }

    private static void BaseUriValidation()
    {
        var validUris = new[]
        {
            "https://api.paymos.io",
            "https://api.paymos.io/",
            "https://sandbox.paymos.io:8443/",
            "http://localhost:8080",
            "http://localhost:8080/",
            "http://127.0.0.1:8080",
            "http://127.0.0.1:8080/",
            "http://[::1]:8080",
            "http://[::1]:8080/"
        };
        foreach (var raw in validUris)
        {
            using var client = new PaymosClient("pk_test_key", "sk_test_secret", baseUri: new Uri(raw, UriKind.Absolute));
            Equal(typeof(PaymosClient), client.GetType());
        }

        Throws<ArgumentException>(() =>
        {
            using var _ = new PaymosClient("pk_test_key", "sk_test_secret", baseUri: new Uri("/relative", UriKind.Relative));
        });

        var invalidUris = new[]
        {
            "http://api.paymos.io",
            "http://example.com:8080",
            "http://loopback:8080",
            "ftp://api.paymos.io",
            "file:///etc/passwd",
            "https://api.paymos.io/v1",
            "https://api.paymos.io/proxy",
            "https://api.paymos.io//",
            "https://api.paymos.io///",
            "http://127.0.0.1:8080/v1",
            "http://127.0.0.1:8080///",
            "https://api.paymos.io/.",
            "https://api.paymos.io/a/..",
            "https://api.paymos.io?foo=bar",
            "https://api.paymos.io/?foo=bar",
            "https://api.paymos.io?",
            "https://api.paymos.io#frag",
            "https://api.paymos.io/#frag",
            "https://api.paymos.io#",
            "https://user:pass@api.paymos.io",
            "https://user@api.paymos.io",
            "https://:pass@api.paymos.io",
            "https://@api.paymos.io",
            "http://user:pass@127.0.0.1:8080",
            "https://user%40evil@api.paymos.io",
            "https://api.paymos.io/%2e"
        };
        foreach (var raw in invalidUris)
        {
            var candidate = new Uri(raw, UriKind.Absolute);
            Throws<ArgumentException>(() =>
            {
                using var _ = new PaymosClient("pk_test_key", "sk_test_secret", baseUri: candidate);
            });
        }

        foreach (var pctRaw in new[]
        {
            "https://api.paymos.io\\v1",
            "https://%6c%6f%63%61%6c%68%6f%73%74",
            "http://%6c%6f%63%61%6c%68%6f%73%74:8080",
            "https://api.paymos.io%2e",
            "http://[::1%25eth0]:8080",
            "http://[::1%251]:8080"
        })
        {
            if (Uri.TryCreate(pctRaw, UriKind.Absolute, out var pctUri))
            {
                Throws<ArgumentException>(() =>
                {
                    using var _ = new PaymosClient("pk_test_key", "sk_test_secret", baseUri: pctUri);
                });
            }
        }
    }

    private static PaymosClient Client(HttpClient http) =>
        new("pk_test_key", "sk_test_secret", http, timeProvider: new FixedTime(), maxRetries: 0, baseDelay: TimeSpan.Zero);

    private static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T error) { return error; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static void True(bool value) { if (!value) throw new Exception("Expected true."); }

    private static void Equal<T>(T expected, T actual)
    {
        if (expected is Array expectedArray && actual is Array actualArray)
        {
            if (!expectedArray.Cast<object?>().SequenceEqual(actualArray.Cast<object?>()))
                throw new Exception("Sequences differ.");
            return;
        }
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected {expected}, got {actual}.");
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1700000000);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<(int Status, string Body, bool ExpectAuthenticated)> _responses = new();
        public List<string> Paths { get; } = [];
        public List<string> Bodies { get; } = [];

        public void Enqueue(int status, string body, bool expectAuthenticated = true) =>
            _responses.Enqueue((status, body, expectAuthenticated));

        public void Complete(int requests)
        {
            Equal(requests, Paths.Count);
            Equal(0, _responses.Count);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var uri = request.RequestUri!;
            Paths.Add($"{request.Method.Method} {uri.PathAndQuery}");
            Bodies.Add(body);
            Equal($"paymos-dotnet/{SdkVersion.Value}", request.Headers.UserAgent.ToString());
            if (_responses.Count == 0)
                throw new Exception($"No stubbed response for {Paths[^1]}.");
            var (status, responseBody, expectAuthenticated) = _responses.Dequeue();
            if (expectAuthenticated)
            {
                var timestamp = request.Headers.GetValues("X-Request-Timestamp").Single();
                Equal("1700000000", timestamp);
                var hash = body.Length == 0
                    ? ""
                    : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
                var payload = $"{timestamp}\n{request.Method.Method}\n{uri.AbsolutePath}\n{uri.Query}\n{hash}";
                using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("sk_test_secret"));
                var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
                Equal($"HMAC-SHA256 pk_test_key:{signature}", request.Headers.GetValues("Authorization").Single());
            }
            else
            {
                True(!request.Headers.Contains("Authorization"));
                True(!request.Headers.Contains("X-Request-Timestamp"));
            }

            return new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(
                    responseBody,
                    Encoding.UTF8,
                    status >= 400 ? "application/problem+json" : "application/json")
            };
        }
    }
}
