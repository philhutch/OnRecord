namespace OnRecord.Application.Chat;

/// <summary>
/// Lets in one request at a time per conversation, from reading the history to logging the turn, so overlapping ones
/// each see the other's turn and can't both slip past the turn limit. Questions and job postings share it. (In this
/// process only: a host that runs several instances needs the log to reject a stale append instead.)
/// </summary>
public sealed class ConversationGates
{
    private readonly SemaphoreSlim[] _gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// Waits until no other request works on the conversation. Disposing the result lets the next one in. Null for a new
    /// conversation, which nobody else can know yet.
    /// </summary>
    public async Task<IDisposable?> EnterAsync(ConversationId? id, CancellationToken cancellationToken = default)
    {
        if (id is not { } requested)
        {
            return null;
        }

        var gate = _gates[(int)((uint)StringComparer.Ordinal.GetHashCode(requested.Value) % (uint)_gates.Length)];
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Entry(gate);
    }

    private sealed class Entry(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
