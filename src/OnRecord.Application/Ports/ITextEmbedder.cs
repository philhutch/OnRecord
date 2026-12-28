namespace OnRecord.Application.Ports;

/// <summary>
/// Turns text into a vector, so texts with a similar meaning get vectors that point the same way. Used only to pick
/// search hints (<see cref="Search.RecordSearch"/>); it never writes any text.
/// </summary>
public interface ITextEmbedder
{
    /// <summary>The most tokens one text can have. Anything after that is ignored.</summary>
    int MaxTokens { get; }

    int CountTokens(string text);

    /// <summary>A vector of length 1. Must be safe to call from several threads at once.</summary>
    float[] Embed(string text);
}
