using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Paymos;

public sealed class PaymosClient : IDisposable
{
    private readonly string _apiKey;
    private readonly string _apiSecret;
    private readonly Uri _baseUri;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly TimeProvider _time;
    private readonly int _maxRetries;
    private readonly TimeSpan _baseDelay;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public CatalogResource Catalog { get; }
    public RateResource Rates { get; }
    public ProjectResource Projects { get; }
    public InvoiceResource Invoices { get; }
    public WithdrawalResource Withdrawals { get; }
    public RefundResource Refunds { get; }
    public PaymentChannelResource PaymentChannels { get; }
    public PaymentChannelDepositResource PaymentChannelDeposits { get; }
    public BalanceResource Balances { get; }
    public SystemResource System { get; }

    public PaymosClient(
        string apiKey,
        string apiSecret,
        HttpClient? httpClient = null,
        Uri? baseUri = null,
        TimeProvider? timeProvider = null,
        int maxRetries = 2,
        TimeSpan? baseDelay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiSecret);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);
        if (baseDelay is { } configuredDelay && configuredDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(baseDelay));

        _apiKey = apiKey;
        _apiSecret = apiSecret;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        _baseUri = ValidateBaseUri(baseUri ?? new Uri("https://api.paymos.io", UriKind.Absolute));
        _time = timeProvider ?? TimeProvider.System;
        _maxRetries = maxRetries;
        _baseDelay = baseDelay ?? TimeSpan.FromMilliseconds(150);

        Catalog = new CatalogResource(this);
        Rates = new RateResource(this);
        Projects = new ProjectResource(this);
        Invoices = new InvoiceResource(this);
        Withdrawals = new WithdrawalResource(this);
        Refunds = new RefundResource(this);
        PaymentChannels = new PaymentChannelResource(this);
        PaymentChannelDeposits = new PaymentChannelDepositResource(this);
        Balances = new BalanceResource(this);
        System = new SystemResource(this);
    }

    internal async Task<T> SendAsync<T>(
        string method,
        string path,
        object? payload = null,
        string query = "",
        bool authenticated = true,
        CancellationToken cancellationToken = default)
    {
        var body = payload is null ? "" : JsonSerializer.Serialize(payload, Json);
        for (var attempt = 0; attempt <= _maxRetries; attempt++)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(_baseUri, path + query));
            if (body.Length > 0)
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            if (authenticated)
            {
                var timestamp = _time.GetUtcNow().ToUnixTimeSeconds()
                    .ToString(global::System.Globalization.CultureInfo.InvariantCulture);
                request.Headers.TryAddWithoutValidation(
                    "Authorization",
                    RequestSigner.AuthorizationHeader(_apiKey, _apiSecret, timestamp, method, path, query, body));
                request.Headers.TryAddWithoutValidation("X-Request-Timestamp", timestamp);
            }
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.ParseAdd($"paymos-dotnet/{SdkVersion.Value}");

            // One deadline spans the whole attempt: send, status inspection and body read. The
            // handler hands the response back at headers (ResponseHeadersRead), so the content read
            // below would only ever see the caller's optional token and could otherwise wait past
            // every configured timeout while a proxy stalls the body. The linked source keeps the
            // caller's cancellation live and reuses HttpClient.Timeout as the per-attempt bound
            // (InfiniteTimeSpan stays infinite by choice). It is disposed after the read, together
            // with the rest of the attempt.
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(_http.Timeout);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    attemptCts.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (attempt < _maxRetries && IsSafe(method))
            {
                await DelayAsync(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                var responseBody = await response.Content
                    .ReadAsStringAsync(attemptCts.Token)
                    .ConfigureAwait(false);
                if (attempt < _maxRetries &&
                    (response.StatusCode == HttpStatusCode.TooManyRequests ||
                     ((int)response.StatusCode >= 500 && IsSafe(method))))
                {
                    await DelayAsync(RetryDelay(response, attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new PaymosApiException((int)response.StatusCode, responseBody, response.Headers);
                if (responseBody.Length == 0)
                    throw new PaymosException("Paymos API returned an empty response.");

                try
                {
                    return JsonSerializer.Deserialize<T>(responseBody, Json)
                        ?? throw new PaymosException("Paymos API returned a null JSON response.");
                }
                catch (JsonException error)
                {
                    throw new PaymosException("Paymos API returned invalid JSON.", error);
                }
            }
        }

        throw new InvalidOperationException("Unreachable retry state.");
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _http.Dispose();
    }

    private TimeSpan Backoff(int attempt) => _baseDelay * Math.Pow(2, attempt);

    private TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (retryAfter?.Date is { } date)
        {
            var delay = date - _time.GetUtcNow();
            return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }
        return Backoff(attempt);
    }

    private Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, _time, cancellationToken);

    private static bool IsSafe(string method) => method is "GET" or "HEAD" or "OPTIONS";

    private static Uri ValidateBaseUri(Uri baseUri)
    {
        if (!baseUri.IsAbsoluteUri)
            throw new ArgumentException("Base URI must be absolute.", nameof(baseUri));

        var raw = baseUri.OriginalString;
        foreach (var ch in raw)
        {
            if (ch <= 0x20 || ch == 0x7F || ch is '%' or '?' or '#' or '@' or '\\')
            {
                throw new ArgumentException(
                    "Base URI must contain only scheme and authority without userinfo, query, fragment, or percent-encoding.",
                    nameof(baseUri));
            }
        }

        if (string.IsNullOrEmpty(baseUri.Host)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new ArgumentException(
                "Base URI must contain only scheme and authority.",
                nameof(baseUri));
        }

        var schemeSeparator = raw.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator <= 0)
            throw new ArgumentException("Base URI must contain only scheme and authority.", nameof(baseUri));

        var rest = raw[(schemeSeparator + 3)..];
        var slashIndex = rest.IndexOf('/', StringComparison.Ordinal);
        var rawAuthority = slashIndex < 0 ? rest : rest[..slashIndex];
        var rawPath = slashIndex < 0 ? string.Empty : rest[slashIndex..];
        if (rawAuthority.Length == 0
            || rawAuthority.EndsWith(':')
            || (rawPath.Length > 0 && !string.Equals(rawPath, "/", StringComparison.Ordinal))
            || !string.Equals(baseUri.AbsolutePath, "/", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Base URI must contain only scheme and authority without a path.",
                nameof(baseUri));
        }

        // The API secret signs every request, so this scheme decides whether that credential is
        // readable in transit. HTTPS in production; plain HTTP only against a loopback host, which
        // is what a local integration test points at. Mirrors the Rust SDK's validate_base_url.
        // Inspect the raw authority host (not baseUri.Host), because .NET System.Uri silently
        // rewrites the literal hostname "loopback" to "localhost" on Uri.Host.
        var isHttps = string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        string rawHost;
        if (rawAuthority.StartsWith('['))
        {
            var closeBracket = rawAuthority.IndexOf(']');
            if (closeBracket <= 1)
                throw new ArgumentException("Base URI has an invalid IPv6 host.", nameof(baseUri));
            rawHost = rawAuthority[1..closeBracket];
        }
        else
        {
            var colonIndex = rawAuthority.IndexOf(':');
            rawHost = colonIndex < 0 ? rawAuthority : rawAuthority[..colonIndex];
        }

        var loopback = string.Equals(rawHost, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(rawHost, out var address) && IPAddress.IsLoopback(address));
        if (!isHttps && !(isHttp && loopback))
        {
            throw new ArgumentException(
                "Base URI must use HTTPS (HTTP is allowed only for loopback tests).",
                nameof(baseUri));
        }

        return raw.EndsWith('/')
            ? new Uri(raw[..^1], UriKind.Absolute)
            : baseUri;
    }

    internal static void ValidateResourceId(
        string value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        var trimmed = value.Trim();
        if (trimmed is "." or "..")
            throw new ArgumentException("Resource ID must not be a dot path segment.", paramName);
    }
}

public sealed class InvoiceResource(PaymosClient client)
{
    public Task<Invoice> CreateAsync(CreateInvoiceRequest payload, CancellationToken cancellationToken = default) =>
        client.SendAsync<Invoice>("POST", "/v1/invoices", payload, cancellationToken: cancellationToken);

    public Task<Invoice> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        ValidateId(id);
        return client.SendAsync<Invoice>(
            "GET", $"/v1/invoices/{RequestSigner.EncodePathSegment(id)}", cancellationToken: cancellationToken);
    }

    public Task<Page<InvoiceListItem>> ListAsync(
        InvoiceListOptions? options = null,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<Page<InvoiceListItem>>(
            "GET", "/v1/invoices", query: RequestSigner.BuildQuery(options), cancellationToken: cancellationToken);

    public Task<Invoice> CancelAsync(string id, string reason, CancellationToken cancellationToken = default)
    {
        ValidateId(id);
        ValidateReason(reason);
        return client.SendAsync<Invoice>(
            "POST", $"/v1/invoices/{RequestSigner.EncodePathSegment(id)}/cancel", new { reason },
            cancellationToken: cancellationToken);
    }

    public Task<Invoice> ConfirmPaymentAsync(
        string id,
        string currency,
        string network,
        CancellationToken cancellationToken = default)
    {
        ValidateId(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(network);
        return client.SendAsync<Invoice>(
            "POST", $"/v1/invoices/{RequestSigner.EncodePathSegment(id)}/confirm-payment",
            new { currency, network }, cancellationToken: cancellationToken);
    }

    public Task<Invoice> SimulatePaymentAsync(
        string id,
        string stage,
        CancellationToken cancellationToken = default)
    {
        ValidateId(id);
        if (stage is not ("paid" or "overpaid" or "underpay" or "cancel" or "paid_late"))
            throw new ArgumentException("Invalid simulation stage.", nameof(stage));
        return client.SendAsync<Invoice>(
            "POST", $"/v1/sandbox/invoices/{RequestSigner.EncodePathSegment(id)}/simulate-payment",
            new { stage }, cancellationToken: cancellationToken);
    }

    public IAsyncEnumerable<InvoiceListItem> IterateAsync(
        InvoiceListOptions? options = null,
        int maxPages = 100,
        CancellationToken cancellationToken = default) =>
        Cursor.Iterate(
            ListAsync,
            options ?? new InvoiceListOptions(),
            value => value.Cursor,
            (value, cursor) => value with { Cursor = cursor },
            maxPages,
            cancellationToken);

    private static void ValidateId(string value) => PaymosClient.ValidateResourceId(value, nameof(value));

    private static void ValidateReason(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 500)
            throw new ArgumentException("Cancellation reason must contain 1 to 500 characters.", nameof(value));
    }
}

public sealed class WithdrawalResource(PaymosClient client)
{
    public Task<WithdrawalOptions> OptionsAsync(CancellationToken cancellationToken = default) =>
        client.SendAsync<WithdrawalOptions>("GET", "/v1/withdrawals/options", cancellationToken: cancellationToken);

    public Task<WithdrawalEstimate> EstimateAsync(
        EstimateWithdrawalRequest payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Network);
        if (payload.DestinationAddress is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(payload.DestinationAddress);
        if (payload.Amount is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(payload.Amount);
        return client.SendAsync<WithdrawalEstimate>(
            "POST", "/v1/withdrawals/estimate", payload, cancellationToken: cancellationToken);
    }

    public Task<Withdrawal> CreateAsync(
        CreateWithdrawalRequest payload,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<Withdrawal>("POST", "/v1/withdrawals", payload, cancellationToken: cancellationToken);

    public Task<Withdrawal> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<Withdrawal>(
            "GET", $"/v1/withdrawals/{RequestSigner.EncodePathSegment(id)}", cancellationToken: cancellationToken);
    }

    public Task<Page<Withdrawal>> ListAsync(
        WithdrawalListOptions? options = null,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<Page<Withdrawal>>(
            "GET", "/v1/withdrawals", query: RequestSigner.BuildQuery(options), cancellationToken: cancellationToken);

    public Task<Withdrawal> CancelAsync(string id, string reason, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            throw new ArgumentException("Cancellation reason must contain 1 to 500 characters.", nameof(reason));
        return client.SendAsync<Withdrawal>(
            "POST", $"/v1/withdrawals/{RequestSigner.EncodePathSegment(id)}/cancel", new { reason },
            cancellationToken: cancellationToken);
    }

    public Task<Withdrawal> SimulateCompletionAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<Withdrawal>(
            "POST", $"/v1/sandbox/withdrawals/{RequestSigner.EncodePathSegment(id)}/simulate-completion",
            cancellationToken: cancellationToken);
    }

    public IAsyncEnumerable<Withdrawal> IterateAsync(
        WithdrawalListOptions? options = null,
        int maxPages = 100,
        CancellationToken cancellationToken = default) =>
        Cursor.Iterate(
            ListAsync,
            options ?? new WithdrawalListOptions(),
            value => value.Cursor,
            (value, cursor) => value with { Cursor = cursor },
            maxPages,
            cancellationToken);
}

public sealed class RefundResource(PaymosClient client)
{
    public Task<Refund> SimulateAsync(string id, string status, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        if (status is not ("completed" or "failed" or "cancelled"))
            throw new ArgumentOutOfRangeException(nameof(status));
        return client.SendAsync<Refund>("POST", $"/v1/sandbox/refunds/{RequestSigner.EncodePathSegment(id)}/simulate",
            new { status }, cancellationToken: cancellationToken);
    }

    public Task<Refund> CreateAsync(
        string invoiceId,
        RefundMode mode,
        string externalOrderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(invoiceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalOrderId);
        if (mode is not (RefundMode.Full or RefundMode.Overpayment))
            throw new ArgumentOutOfRangeException(nameof(mode));
        return client.SendAsync<Refund>(
            "POST", "/v1/refunds", new { invoiceId, mode, externalOrderId },
            cancellationToken: cancellationToken);
    }

    public Task<Refund> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<Refund>(
            "GET", $"/v1/refunds/{RequestSigner.EncodePathSegment(id)}", cancellationToken: cancellationToken);
    }

    public Task<Page<Refund>> ListAsync(
        RefundListOptions? options = null,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<Page<Refund>>(
            "GET", "/v1/refunds", query: RequestSigner.BuildQuery(options), cancellationToken: cancellationToken);

    public IAsyncEnumerable<Refund> IterateAsync(
        RefundListOptions? options = null,
        int maxPages = 100,
        CancellationToken cancellationToken = default) =>
        Cursor.Iterate(
            ListAsync,
            options ?? new RefundListOptions(),
            value => value.Cursor,
            (value, cursor) => value with { Cursor = cursor },
            maxPages,
            cancellationToken);
}

public sealed class PaymentChannelResource(PaymosClient client)
{
    /// <summary>
    /// Creates a channel — or hands back the one that already exists. The same project plus external
    /// id answers 200 with the existing channel instead of 201 with a duplicate; both bodies are a
    /// channel, so a caller never inspects the status and calling this on every checkout is safe.
    /// </summary>
    public Task<PaymentChannel> CreateAsync(
        CreatePaymentChannelRequest payload,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<PaymentChannel>(
            "POST", "/v1/payment-channels", payload, cancellationToken: cancellationToken);

    public Task<PaymentChannel> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<PaymentChannel>(
            "GET", $"/v1/payment-channels/{RequestSigner.EncodePathSegment(id)}",
            cancellationToken: cancellationToken);
    }

    /// <summary>An ordinary keyset page: <c>NextCursor</c> is null on the last page.</summary>
    public Task<Page<PaymentChannel>> ListAsync(
        PaymentChannelListOptions? options = null,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<Page<PaymentChannel>>(
            "GET", "/v1/payment-channels", query: RequestSigner.BuildQuery(options),
            cancellationToken: cancellationToken);

    /// <summary>Returns the updated channel — this is not a void call.</summary>
    public Task<PaymentChannel> BlockAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<PaymentChannel>(
            "POST", $"/v1/payment-channels/{RequestSigner.EncodePathSegment(id)}/block",
            cancellationToken: cancellationToken);
    }

    /// <summary>Returns the updated channel — this is not a void call.</summary>
    public Task<PaymentChannel> UnblockAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<PaymentChannel>(
            "POST", $"/v1/payment-channels/{RequestSigner.EncodePathSegment(id)}/unblock",
            cancellationToken: cancellationToken);
    }

    /// <summary>Sandbox only — a production credential gets an error, not a deposit.</summary>
    public Task<PaymentChannelDeposit> SimulateDepositAsync(
        string id,
        SimulateDepositRequest payload,
        CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Network);
        return client.SendAsync<PaymentChannelDeposit>(
            "POST", $"/v1/sandbox/payment-channels/{RequestSigner.EncodePathSegment(id)}/simulate-deposit",
            payload, cancellationToken: cancellationToken);
    }

    public IAsyncEnumerable<PaymentChannel> IterateAsync(
        PaymentChannelListOptions? options = null,
        int maxPages = 100,
        CancellationToken cancellationToken = default) =>
        Cursor.Iterate(
            ListAsync,
            options ?? new PaymentChannelListOptions(),
            value => value.Cursor,
            (value, cursor) => value with { Cursor = cursor },
            maxPages,
            cancellationToken);
}

public sealed class PaymentChannelDepositResource(PaymosClient client)
{
    public Task<PaymentChannelDeposit> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(id);
        return client.SendAsync<PaymentChannelDeposit>(
            "GET", $"/v1/payment-channel-deposits/{RequestSigner.EncodePathSegment(id)}",
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Reads ONE page of the confirmed-deposit feed. Deliberately not named <c>ListAsync</c> and
    /// deliberately without an <c>IterateAsync</c>: the feed has no end, so a helper that loops until
    /// the cursor is empty would either spin forever or stop on the first quiet page and leave a
    /// merchant's reconciliation silently behind. Store <see cref="PaymentChannelDepositFeedPage.NextCursor"/>
    /// after every poll — it is always present — and resume from it.
    /// </summary>
    public Task<PaymentChannelDepositFeedPage> ReadAsync(
        PaymentChannelDepositFeedOptions? options = null,
        CancellationToken cancellationToken = default) =>
        client.SendAsync<PaymentChannelDepositFeedPage>(
            "GET", "/v1/payment-channel-deposits", query: RequestSigner.BuildQuery(options),
            cancellationToken: cancellationToken);
}

public sealed class CatalogResource(PaymosClient client)
{
    public Task<Catalog> GetAsync(CancellationToken cancellationToken = default) =>
        client.SendAsync<Catalog>(
            "GET",
            "/v1/catalog",
            cancellationToken: cancellationToken,
            authenticated: false);
}

public sealed class RateResource(PaymosClient client)
{
    public Task<Rates> GetAsync(
        RatesOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var query = options is null
            ? ""
            : RequestSigner.BuildQuery(new Dictionary<string, object?>
            {
                ["currency"] = options.Currency,
                ["fiat"] = options.Fiat
            });
        return client.SendAsync<Rates>("GET", "/v1/rates", query: query, cancellationToken: cancellationToken);
    }
}

public sealed class ProjectResource(PaymosClient client)
{
    public Task<ProjectPaymentMethods> PaymentMethodsAsync(
        string projectId,
        CancellationToken cancellationToken = default)
    {
        PaymosClient.ValidateResourceId(projectId);
        return client.SendAsync<ProjectPaymentMethods>(
            "GET",
            $"/v1/projects/{RequestSigner.EncodePathSegment(projectId)}/payment-methods",
            cancellationToken: cancellationToken);
    }
}

public sealed class BalanceResource(PaymosClient client)
{
    public Task<IReadOnlyList<Balance>> GetAsync(CancellationToken cancellationToken = default) =>
        client.SendAsync<IReadOnlyList<Balance>>("GET", "/v1/balances", cancellationToken: cancellationToken);
}

public sealed class SystemResource(PaymosClient client)
{
    public Task<ServerTime> TimeAsync(CancellationToken cancellationToken = default) =>
        client.SendAsync<ServerTime>(
            "GET",
            "/v1/time",
            cancellationToken: cancellationToken,
            authenticated: false);
}

internal static class Cursor
{
    public static async IAsyncEnumerable<TItem> Iterate<TItem, TOptions>(
        Func<TOptions?, CancellationToken, Task<Page<TItem>>> fetch,
        TOptions initial,
        Func<TOptions, string?> readCursor,
        Func<TOptions, string, TOptions> writeCursor,
        int maxPages,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where TOptions : class
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPages, 1);

        var options = initial;
        var cursor = readCursor(options);
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(cursor))
            seenCursors.Add(cursor);
        for (var pageNumber = 0; pageNumber < maxPages; pageNumber++)
        {
            var page = await fetch(options, cancellationToken).ConfigureAwait(false);
            foreach (var item in page.Items)
                yield return item;
            if (string.IsNullOrEmpty(page.NextCursor))
                yield break;
            if (!seenCursors.Add(page.NextCursor))
                throw new PaymosException("Paymos API returned the same pagination cursor twice.");
            cursor = page.NextCursor;
            options = writeCursor(options, cursor);
        }
    }
}
