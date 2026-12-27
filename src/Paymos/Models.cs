using System.Text.Json;
using System.Text.Json.Serialization;

namespace Paymos;

[JsonConverter(typeof(InvoiceStatusJsonConverter))]
public readonly record struct InvoiceStatus(string Value)
{
    public static readonly InvoiceStatus AwaitingClient = new("awaiting_client");
    public static readonly InvoiceStatus AwaitingPayment = new("awaiting_payment");
    public static readonly InvoiceStatus Confirming = new("confirming");
    public static readonly InvoiceStatus UnderpaidWaiting = new("underpaid_waiting");
    public static readonly InvoiceStatus Paid = new("paid");
    public static readonly InvoiceStatus PaidOver = new("paid_over");
    public static readonly InvoiceStatus Underpaid = new("underpaid");
    public static readonly InvoiceStatus Expired = new("expired");
    public static readonly InvoiceStatus Cancelled = new("cancelled");

    public override string ToString() => Value;
}

[JsonConverter(typeof(WithdrawalStatusJsonConverter))]
public readonly record struct WithdrawalStatus(string Value)
{
    public static readonly WithdrawalStatus Created = new("created");
    public static readonly WithdrawalStatus PendingReview = new("pending_review");
    public static readonly WithdrawalStatus SignatureCreated = new("signed");
    public static readonly WithdrawalStatus Cancelling = new("cancelling");
    public static readonly WithdrawalStatus Completed = new("completed");
    public static readonly WithdrawalStatus Failed = new("failed");
    public static readonly WithdrawalStatus Cancelled = new("cancelled");

    public override string ToString() => Value;
}

[JsonConverter(typeof(InvoiceProductJsonConverter))]
public sealed record InvoiceProduct
{
    public required string Title { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    /// <summary>
    /// Deprecated compatibility property preserved from v1.5.0. Never serialized onto outbound
    /// Merchant API requests; populated when reading legacy JSON containing <c>image_url</c>.
    /// </summary>
    [JsonIgnore]
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public string? ImageUrl { get; init; }

    public required int Quantity { get; init; }
    public required string UnitAmount { get; init; }
}

public sealed record CreateInvoiceRequest(
    string ProjectId,
    string Amount,
    string Currency,
    string ExternalOrderId,
    string? Network = null,
    byte? CustomerFeePercent = null,
    string? ClientId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<InvoiceProduct>? Products { get; init; }
}

public sealed record InvoiceListOptions(
    int? Limit = null,
    string? Cursor = null,
    IReadOnlyList<InvoiceStatus>? Status = null,
    string? ExternalOrderId = null,
    string? ProjectId = null,
    long? CreatedFrom = null,
    long? CreatedTo = null);

public sealed record Order
{
    public required string ExternalId { get; init; }
    public string? ClientId { get; init; }
    public required string Amount { get; init; }
    public required string Currency { get; init; }
    public string? Network { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<InvoiceProduct>? Products { get; init; }
}

public sealed record Transfer
{
    public required string TxHash { get; init; }
    public required string Amount { get; init; }
    public required string Status { get; init; }
    public required long CreatedAt { get; init; }
    public long? ConfirmedAt { get; init; }
    public int? RequiredConfirmations { get; init; }
    public long? EstimatedConfirmationAt { get; init; }
    public string? ExplorerUrl { get; init; }
}

public sealed record Payment
{
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required long ChainId { get; init; }
    public string? ContractAddress { get; init; }
    public required string Expected { get; init; }
    public string? Address { get; init; }
    public string? ExchangeRate { get; init; }
    public string? Paid { get; init; }
    public string? Remaining { get; init; }
    public string? Fee { get; init; }
    public string? Net { get; init; }
    public IReadOnlyList<Transfer>? Transfers { get; init; }
}

public sealed record Invoice
{
    public required string InvoiceId { get; init; }
    public required string ProjectId { get; init; }
    public required InvoiceStatus Status { get; init; }
    public required bool IsFinal { get; init; }
    public required bool IsTest { get; init; }
    public required string PaymentUrl { get; init; }
    public required Order Order { get; init; }
    public Payment? Payment { get; init; }
    public required long CreatedAt { get; init; }
    public required long UpdatedAt { get; init; }
    public long? ExpiresAt { get; init; }
    public long? CompletedAt { get; init; }

    /// <summary>
    /// invoice-late-payment: the late-payment fact — money crossed the invoice's total after it had
    /// already closed as expired/underpaid. Unix seconds; the server omits
    /// the field while the invoice has no late mark, so it reads null then. <see cref="Status"/> keeps its
    /// terminal meaning — this marker travels beside it.
    /// </summary>
    public long? PaidLateAt { get; init; }
}

public sealed record InvoiceListItem
{
    public required string InvoiceId { get; init; }
    public required string ProjectId { get; init; }
    public required string ExternalOrderId { get; init; }
    public string? ClientId { get; init; }
    public required InvoiceStatus Status { get; init; }
    public required bool IsFinal { get; init; }
    public required bool IsTest { get; init; }
    public required string Amount { get; init; }
    public required string Currency { get; init; }
    public string? Network { get; init; }
    public required long CreatedAt { get; init; }
    public long? ExpiresAt { get; init; }
    public long? CompletedAt { get; init; }

    /// <summary>invoice-late-payment: additive late mark, Unix seconds; omitted, so null, while there is no mark.</summary>
    public long? PaidLateAt { get; init; }
}

public sealed record CreateWithdrawalRequest(
    string DestinationAddress,
    string Network,
    string Currency,
    string Amount,
    string ExternalOrderId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? MaxFee = null);

public sealed record WithdrawalListOptions(
    int? Limit = null,
    string? Cursor = null,
    IReadOnlyList<WithdrawalStatus>? Status = null,
    string? ExternalOrderId = null,
    long? CreatedFrom = null,
    long? CreatedTo = null);

public sealed record Withdrawal
{
    public required string WithdrawalId { get; init; }
    public required string ExternalOrderId { get; init; }
    public required WithdrawalStatus Status { get; init; }
    public required bool IsFinal { get; init; }
    public required bool IsTest { get; init; }
    public required string Amount { get; init; }
    public string? Fee { get; init; }
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required string DestinationAddress { get; init; }
    public string? TxHash { get; init; }
    public string? ExplorerUrl { get; init; }
    public required long CreatedAt { get; init; }
    public long? CompletedAt { get; init; }
    public long? FailedAt { get; init; }
    public long? CancelledAt { get; init; }
}

[JsonConverter(typeof(RefundModeJsonConverter))]
public enum RefundMode
{
    Full,
    Overpayment
}

/// <summary>CreatedFrom and CreatedTo use RFC 3339 timestamps with a timezone.</summary>
public sealed record RefundListOptions(
    int? Limit = null,
    string? Cursor = null,
    string? InvoiceId = null,
    IReadOnlyList<WithdrawalStatus>? Status = null,
    string? CreatedFrom = null,
    string? CreatedTo = null);

public sealed record Refund
{
    public string? Type { get; init; }
    public string? ProjectId { get; init; }
    public required string WithdrawalId { get; init; }
    public required string InvoiceId { get; init; }
    public required RefundMode Mode { get; init; }
    public required string ExternalOrderId { get; init; }
    public required WithdrawalStatus Status { get; init; }
    public required bool IsFinal { get; init; }
    public required bool IsTest { get; init; }
    public required string Amount { get; init; }
    public string? Fee { get; init; }
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required string DestinationAddress { get; init; }
    public required string FirstSender { get; init; }
    public string? TxHash { get; init; }
    public string? ExplorerUrl { get; init; }
    public required long CreatedAt { get; init; }
    public long? CompletedAt { get; init; }
    public long? FailedAt { get; init; }
    public long? CancelledAt { get; init; }
}

public sealed record Page<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public string? NextCursor { get; init; }
}

/// <summary>The three lifecycle stages the sandbox can drive a simulated deposit to.</summary>
[JsonConverter(typeof(SimulateDepositStageJsonConverter))]
public enum SimulateDepositStage
{
    Confirming,
    Reorged,
    Confirmed
}

public sealed record CreatePaymentChannelRequest(string ProjectId, string ExternalId);

/// <summary>
/// Sandbox deposit input. <c>Network</c> is REQUIRED. <c>Stage</c> defaults to confirmed and is
/// omitted from the body entirely when left null — never sent as null or an empty string.
/// </summary>
public sealed record SimulateDepositRequest(
    string Amount,
    string Currency,
    string Network,
    SimulateDepositStage? Stage = null);

public sealed record PaymentChannelListOptions(
    int? Limit = null,
    string? Cursor = null,
    IReadOnlyList<string>? Status = null,
    string? ExternalId = null,
    string? ProjectId = null);

/// <summary>
/// Feed filters. <c>ConfirmedFrom</c> is an initial-sync lower bound for the very first poll, NOT the
/// resume mechanism — afterwards a merchant resumes from the stored <c>NextCursor</c>.
/// </summary>
public sealed record PaymentChannelDepositFeedOptions(
    int? Limit = null,
    string? Cursor = null,
    string? ProjectId = null,
    string? PaymentChannelId = null,
    long? ConfirmedFrom = null);

public sealed record PaymentChannelToken
{
    public required string Symbol { get; init; }

    /// <summary>
    /// Absent means "cannot quote a minimum right now" — never "no minimum".
    /// </summary>
    public string? MinimumDeposit { get; init; }
}

public sealed record PaymentChannelNetwork
{
    /// <summary>Rail code, for example <c>TRC20</c> — not a chain nickname.</summary>
    public required string Network { get; init; }

    public required string Status { get; init; }

    /// <summary>Absent until this rail provisions, and never changes afterwards.</summary>
    public string? Address { get; init; }

    public required IReadOnlyList<PaymentChannelToken> Tokens { get; init; }
}

public sealed record PaymentChannel
{
    public required string Id { get; init; }
    public required string ProjectId { get; init; }
    public required string ExternalId { get; init; }
    public required string Status { get; init; }
    public required bool IsAcceptingPayments { get; init; }
    public required bool IsFullyProvisioned { get; init; }
    public required bool IsTest { get; init; }
    public required decimal AppliedFeePercent { get; init; }
    public required byte CustomerFeePercent { get; init; }
    public required IReadOnlyList<PaymentChannelNetwork> Networks { get; init; }
    public required long CreatedAt { get; init; }
    public required long UpdatedAt { get; init; }
}

/// <summary>
/// The full payment-channel deposit wire shape — also the <c>data</c> payload of all three
/// <c>payment_channel.deposit.*</c> webhook events, so <see cref="WebhookVerifier.ConstructEvent{TData}"/>
/// decodes one straight into this record with no extra code.
/// <para>
/// ORDERING — <c>confirming</c> and <c>reorged</c> are ADVISORY and may arrive out of order: a
/// <c>confirming</c> event can land after the <c>confirmed</c> for the same deposit, and a
/// <c>reorged</c> event can be superseded by a later <c>confirmed</c>. Credit a merchant only on
/// <c>payment_channel.deposit.confirmed</c> with <see cref="IsFinal"/> true, and never let an
/// advisory event regress a deposit already known to be confirmed — crediting on <c>confirming</c>
/// releases goods against money a reorg can still take back.
/// </para>
/// </summary>
public sealed record PaymentChannelDeposit
{
    public required string Id { get; init; }
    public required string PaymentChannelId { get; init; }
    public required string ProjectId { get; init; }
    public required string PaymentChannelExternalId { get; init; }
    public required string Status { get; init; }
    public required bool IsFinal { get; init; }
    public required bool IsTest { get; init; }
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required long ChainId { get; init; }
    public string? ContractAddress { get; init; }
    public required string Gross { get; init; }
    public required string Fee { get; init; }
    public required string Net { get; init; }
    public required decimal AppliedFeePercent { get; init; }
    public required byte CustomerFeePercent { get; init; }
    public required string TxHash { get; init; }
    public required string TransferId { get; init; }
    public string? SourceAddress { get; init; }
    public required string DestinationAddress { get; init; }
    public required long BlockHeight { get; init; }
    public long? FirstIncludedBlockTimestamp { get; init; }
    public string? ExplorerUrl { get; init; }
    public required long CreatedAt { get; init; }
    public required long UpdatedAt { get; init; }
    public long? ConfirmedAt { get; init; }
}

/// <summary>
/// The one feed position that could not be rendered, and why. Without it a stuck feed is
/// byte-identical to a quiet day, and a merchant cannot tell "no new payments" from
/// "I am not seeing my money". Reason codes: <c>booked_auth_missing</c>, <c>inconsistent</c>,
/// <c>deposit_missing</c>, <c>channel_missing</c>, <c>transfer_missing</c>, <c>not_confirmed</c>.
/// </summary>
public sealed record PaymentChannelDepositFeedBlockage
{
    public required string DepositId { get; init; }
    public required string Reason { get; init; }
}

/// <summary>
/// One page of the confirmed-deposit feed. Deliberately NOT <see cref="Page{T}"/>:
/// <see cref="NextCursor"/> is non-nullable and always present, including on an empty page, because
/// feed positions are global across all merchants and a filtered poller still has to advance past the
/// ones it skipped. There is no last page — money keeps arriving — so never stop on the cursor.
/// </summary>
public sealed record PaymentChannelDepositFeedPage
{
    public required IReadOnlyList<PaymentChannelDeposit> Items { get; init; }
    public required string NextCursor { get; init; }
    public PaymentChannelDepositFeedBlockage? Blocked { get; init; }
}

public sealed record Balance
{
    public required string Currency { get; init; }
    public required string Available { get; init; }
}

public sealed record ServerTime
{
    [JsonPropertyName("server_time")]
    public required long ServerTimeSeconds { get; init; }
}

public sealed record Catalog
{
    public required string MinInvoiceUsd { get; init; }
    public required string MaxInvoiceUsd { get; init; }
    public required IReadOnlyList<string> FiatCurrencies { get; init; }
    public required IReadOnlyList<CatalogItem> Items { get; init; }
}

public sealed record CatalogItem
{
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required long ChainId { get; init; }
    public required int TokenDecimals { get; init; }
    public required int WithdrawalAmountPrecision { get; init; }
    public string? ContractAddress { get; init; }
    public required string DepositStatus { get; init; }
    public required string WithdrawalStatus { get; init; }
    public string? MinDeposit { get; init; }
    public string? MinWithdrawal { get; init; }
}

public sealed record RatesOptions(
    IReadOnlyList<string>? Currency = null,
    IReadOnlyList<string>? Fiat = null);

public sealed record Rates
{
    public required IReadOnlyList<RateItem> Items { get; init; }
}

public sealed record RateItem
{
    public required string Currency { get; init; }
    public required string Fiat { get; init; }
    public required string Rate { get; init; }
    public required long AsOf { get; init; }
}

public sealed record ProjectPaymentMethods
{
    public required string ProjectId { get; init; }
    public required bool IsTest { get; init; }
    public required string MinInvoiceUsd { get; init; }
    public required string MaxInvoiceUsd { get; init; }
    public string? MaxDepositUsd { get; init; }
    public required byte CustomerFeePercent { get; init; }
    public required int PaymentWindowSeconds { get; init; }
    public required IReadOnlyList<string> FiatCurrencies { get; init; }
    public required IReadOnlyList<ProjectPaymentMethodItem> Items { get; init; }
}

public sealed record ProjectPaymentMethodItem
{
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required long ChainId { get; init; }
    public required int TokenDecimals { get; init; }
    public string? ContractAddress { get; init; }
    public required string Status { get; init; }
    public string? MinDeposit { get; init; }
}

public sealed record WithdrawalOptions
{
    public required bool IsTest { get; init; }
    public required IReadOnlyList<WithdrawalOptionItem> Items { get; init; }
    public required WithdrawalLimits Limits { get; init; }
}

public sealed record WithdrawalOptionItem
{
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required long ChainId { get; init; }
    public required int TokenDecimals { get; init; }
    public required int WithdrawalAmountPrecision { get; init; }
    public required string Status { get; init; }
    public string? MinAmount { get; init; }
    public string? Fee { get; init; }
    public string? ColdDestinationFee { get; init; }
}

public sealed record WithdrawalLimits
{
    public string? MaxAmountUsd { get; init; }
    public int? MaxActive { get; init; }
    public int? FreeSlots { get; init; }
    public required bool WhitelistRequired { get; init; }
}

public sealed record EstimateWithdrawalRequest(
    string Currency,
    string Network,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? DestinationAddress = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Amount = null);

public sealed record WithdrawalEstimate
{
    public required string Currency { get; init; }
    public required string Network { get; init; }
    public required int TokenDecimals { get; init; }
    public required int WithdrawalAmountPrecision { get; init; }
    public required string MinAmount { get; init; }
    public required string Fee { get; init; }
    public string? ColdDestinationFee { get; init; }
    public required string DestinationState { get; init; }
    public required bool PricedBlind { get; init; }
    public required bool Binding { get; init; }
    public required long EstimatedAt { get; init; }
    public string? Amount { get; init; }
    public string? RecipientAmount { get; init; }
    public string? TotalDebit { get; init; }
    public required string AvailableBalance { get; init; }
    public bool? SufficientBalance { get; init; }
    public required IReadOnlyList<string> Blockers { get; init; }
}

public sealed record WebhookEvent<TData>
{
    public required string EventId { get; init; }
    public required string EventType { get; init; }
    public required int Version { get; init; }
    public required long OccurredAt { get; init; }
    public required TData Data { get; init; }
}

internal sealed class InvoiceProductJsonConverter : JsonConverter<InvoiceProduct>
{
    public override InvoiceProduct Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Invoice product must be a JSON object.");

        string? title = null;
        string? description = null;
        string? imageUrl = null;
        int? quantity = null;
        string? unitAmount = null;
        var comparison = options.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (title is null || quantity is null || unitAmount is null)
                    throw new JsonException("Invoice product is missing required properties.");

                return new InvoiceProduct
                {
                    Title = title,
                    Description = description,
                    ImageUrl = imageUrl,
                    Quantity = quantity.Value,
                    UnitAmount = unitAmount
                };
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException("Expected property name in invoice product.");

            var propertyName = reader.GetString();
            if (!reader.Read())
                throw new JsonException("Unexpected end of invoice product JSON.");

            if (string.Equals(propertyName, "title", comparison))
            {
                title = reader.TokenType switch
                {
                    JsonTokenType.Null => null,
                    JsonTokenType.String => reader.GetString(),
                    _ => throw new JsonException("Invoice product title must be a string.")
                };
            }
            else if (string.Equals(propertyName, "description", comparison))
            {
                description = reader.TokenType switch
                {
                    JsonTokenType.Null => null,
                    JsonTokenType.String => reader.GetString(),
                    _ => throw new JsonException("Invoice product description must be a string or null.")
                };
            }
            else if (string.Equals(propertyName, "image_url", comparison) || string.Equals(propertyName, "imageUrl", comparison))
            {
                imageUrl = reader.TokenType switch
                {
                    JsonTokenType.Null => null,
                    JsonTokenType.String => reader.GetString(),
                    _ => throw new JsonException("Invoice product image_url must be a string or null.")
                };
            }
            else if (string.Equals(propertyName, "quantity", comparison))
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var parsedQuantity))
                    throw new JsonException("Invoice product quantity must be a 32-bit integer.");
                quantity = parsedQuantity;
            }
            else if (string.Equals(propertyName, "unit_amount", comparison) || string.Equals(propertyName, "unitAmount", comparison))
            {
                unitAmount = reader.TokenType switch
                {
                    JsonTokenType.Null => null,
                    JsonTokenType.String => reader.GetString(),
                    _ => throw new JsonException("Invoice product unit_amount must be a string.")
                };
            }
            else
            {
                reader.Skip();
            }
        }

        throw new JsonException("Unexpected end of invoice product JSON.");
    }

    public override void Write(Utf8JsonWriter writer, InvoiceProduct value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("title", value.Title);
        if (value.Description is not null)
            writer.WriteString("description", value.Description);
        writer.WriteNumber("quantity", value.Quantity);
        writer.WriteString("unit_amount", value.UnitAmount);
        writer.WriteEndObject();
    }
}

internal sealed class InvoiceStatusJsonConverter : JsonConverter<InvoiceStatus>
{
    public override InvoiceStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("Invoice status must be a string."));

    public override void Write(Utf8JsonWriter writer, InvoiceStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

internal sealed class WithdrawalStatusJsonConverter : JsonConverter<WithdrawalStatus>
{
    public override WithdrawalStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("Withdrawal status must be a string."));

    public override void Write(Utf8JsonWriter writer, WithdrawalStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

internal sealed class RefundModeJsonConverter : JsonConverter<RefundMode>
{
    public override RefundMode Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() switch
        {
            "full" => RefundMode.Full,
            "overpayment" => RefundMode.Overpayment,
            var other => throw new JsonException($"Unknown refund mode: {other}.")
        };

    public override void Write(Utf8JsonWriter writer, RefundMode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            RefundMode.Full => "full",
            RefundMode.Overpayment => "overpayment",
            _ => throw new JsonException($"Unknown refund mode: {value}.")
        });
}

internal sealed class SimulateDepositStageJsonConverter : JsonConverter<SimulateDepositStage>
{
    public override SimulateDepositStage Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() switch
        {
            "confirming" => SimulateDepositStage.Confirming,
            "reorged" => SimulateDepositStage.Reorged,
            "confirmed" => SimulateDepositStage.Confirmed,
            var other => throw new JsonException($"Unknown deposit simulation stage: {other}.")
        };

    public override void Write(Utf8JsonWriter writer, SimulateDepositStage value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            SimulateDepositStage.Confirming => "confirming",
            SimulateDepositStage.Reorged => "reorged",
            SimulateDepositStage.Confirmed => "confirmed",
            _ => throw new JsonException($"Unknown deposit simulation stage: {value}.")
        });
}
