using System.Diagnostics;
using System.Text;
using OnRecord.Application.Ports;
using OnRecord.Application.Telemetry;

namespace OnRecord.Application.Chat;

/// <summary>What the model calls for one question or posting have used.</summary>
internal sealed class ModelUse
{
    public int Calls { get; set; }

    public long ReservedTokens { get; set; }

    public long InputTokens { get; set; }

    public long OutputTokens { get; set; }

    public void Add(ModelUse other)
    {
        Calls += other.Calls;
        ReservedTokens += other.ReservedTokens;
        InputTokens += other.InputTokens;
        OutputTokens += other.OutputTokens;
    }
}

/// <summary>
/// A model's reply. Its reservation is settled while the reply is used already, or once <see cref="Settling"/> is done for a caller that
/// has the time to wait for it.
/// </summary>
internal sealed record MeteredReply(ChatModelReply Reply, Task Settling);

/// <summary>The chat model behind the daily budget: every call reserves the most it could use, and settles what it did use.</summary>
internal sealed class MeteredModel
{
    /// <summary>Tokens reserved per call for the provider's own framing: its tool-use prompt, roles and tool schemas.</summary>
    internal const int CallOverheadTokens = 1_000;

    /// <summary>Tokens reserved per content block for its framing.</summary>
    internal const int BlockOverheadTokens = 16;

    private readonly IChatModel _model;
    private readonly IUsageGuard _usageGuard;
    private readonly OnRecordMetrics? _metrics;

    public MeteredModel(IChatModel model, IUsageGuard usageGuard, OnRecordMetrics? metrics = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _usageGuard = usageGuard ?? throw new ArgumentNullException(nameof(usageGuard));
        _metrics = metrics;
    }

    /// <summary>Reserves budget for one model call, makes it and starts to settle the reservation. Null when the budget can't cover it.</summary>
    /// <param name="use">Gets what this call used. Calls that run at the same time each need their own.</param>
    public async Task<MeteredReply?> CallAsync(
        UsageRequest usageRequest, ChatRequest request, int round, ModelUse use, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var estimatedTokens = EstimateTokens(request);
        var reservation = await _usageGuard.ReserveAsync(usageRequest, estimatedTokens, cancellationToken).ConfigureAwait(false);
        if (reservation is null)
        {
            return null;
        }

        use.Calls++;
        use.ReservedTokens += reservation.Tokens;
        _metrics?.RecordTokenReservation(reservation.Tokens);

        using var modelActivity = OnRecordTelemetry.StartModelCall(round, reservation.Tokens);

        ChatModelReply reply;
        try
        {
            reply = await _model.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            modelActivity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            modelActivity?.SetTag("error.type", ex.GetType().FullName);
            // Failed or cancelled: the provider may still have billed it, so settle the full reservation on its own
            // day. Settling (rather than leaving it open) keeps a failure from holding budget forever.
            await _usageGuard.SettleAsync(reservation, new ChatUsage(reservation.Tokens, 0), CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }

        use.InputTokens += reply.Usage.InputTokens;
        use.OutputTokens += reply.Usage.OutputTokens;
        OnRecordTelemetry.RecordModelUsage(modelActivity, _metrics, reply.Usage, reply.StopReason);

        // If a provider omitted usage (for example a local or OpenAI-compatible server), settle the full
        // reservation so the daily token budget still holds.
        var settledUsage = reply.UsageReported ? reply.Usage : new ChatUsage(reservation.Tokens, 0);
        return new MeteredReply(reply, _usageGuard.SettleAsync(reservation, settledUsage, CancellationToken.None));
    }

    /// <summary>
    /// An upper bound on one call's tokens, not an average: one input token per UTF-8 byte (a byte-level tokenizer
    /// never needs more), framing overheads, and the full output allowance of the request (which includes the model's reasoning).
    /// Settling then swaps this for the real, much smaller, usage.
    /// </summary>
    internal long EstimateTokens(ChatRequest request)
    {
        static long Bytes(string text) => Encoding.UTF8.GetByteCount(text);

        long tokens = CallOverheadTokens + Bytes(request.Instructions);
        foreach (var tool in request.Tools)
        {
            tokens += BlockOverheadTokens + Bytes(tool.Name) + Bytes(tool.Description) + Bytes(tool.InputSchema.GetRawText());
        }

        foreach (var message in request.Messages)
        {
            foreach (var content in message.Content)
            {
                tokens += BlockOverheadTokens + content switch
                {
                    TextContent t => Bytes(t.Text),
                    ToolCallContent c => Bytes(c.Id) + Bytes(c.Name) + Bytes(c.Arguments.GetRawText()),
                    ToolResultContent r => Bytes(r.CallId) + Bytes(r.Result),
                    ProviderContent p => Bytes(p.Data),
                    _ => 0,
                };
            }
        }

        return tokens + (request.MaxOutputTokens ?? _model.MaxOutputTokens);
    }
}
