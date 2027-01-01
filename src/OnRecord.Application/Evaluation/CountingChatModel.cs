using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Application.Evaluation;

/// <summary>Passes calls through and counts model calls, tool calls and tokens since the last reset. Calls may run at the same time.</summary>
internal sealed class CountingChatModel(IChatModel inner) : IChatModel
{
    private readonly Lock _gate = new();
    private readonly List<string> _toolCalls = [];
    private int _calls;
    private long _inputTokens;
    private long _outputTokens;

    public int MaxOutputTokens => inner.MaxOutputTokens;

    public void Reset()
    {
        lock (_gate)
        {
            _calls = 0;
            _toolCalls.Clear();
            _inputTokens = 0;
            _outputTokens = 0;
        }
    }

    public LiveUsage UsageOver(TimeSpan elapsed)
    {
        lock (_gate)
        {
            return new LiveUsage(_calls, [.. _toolCalls], _inputTokens, _outputTokens, elapsed);
        }
    }

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _calls++;
        }

        var reply = await inner.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _inputTokens += reply.Usage.InputTokens;
            _outputTokens += reply.Usage.OutputTokens;
            foreach (var part in reply.Content)
            {
                Console.Out.WriteLine("DIAG " + (part switch
                {
                    TextContent t => "SAY " + t.Text.Replace("\n", "\\n", StringComparison.Ordinal),
                    ToolCallContent c => "CALL " + c.Name + " " + c.Arguments.GetRawText(),
                    _ => part.GetType().Name,
                }));
            }

            if (reply.StopReason == ChatStopReason.ToolCalls)
            {
                _toolCalls.AddRange(reply.ToolCalls.Select(c => c.Name));
            }
        }

        return reply;
    }
}
