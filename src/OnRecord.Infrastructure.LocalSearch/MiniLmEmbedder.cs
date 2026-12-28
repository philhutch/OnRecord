using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.LocalSearch;

/// <summary>
/// all-MiniLM-L6-v2, a small sentence embedding model, on ONNX Runtime. It runs on the CPU inside this process, so the
/// question and the record are not sent anywhere. <c>scripts/get-search-model.sh</c> gets the files.
/// </summary>
public sealed class MiniLmEmbedder : ITextEmbedder, IDisposable
{
    public const string ModelFile = "model.onnx";
    public const string VocabularyFile = "vocab.txt";

    private const int TokenLimit = 128;
    private const string Output = "last_hidden_state";

    private static readonly string[] Inputs = ["input_ids", "attention_mask", "token_type_ids"];

    private readonly BertTokenizer _tokenizer;
    private readonly InferenceSession _session;

    /// <param name="folder">The folder that holds <see cref="ModelFile"/> and <see cref="VocabularyFile"/>.</param>
    /// <exception cref="FileNotFoundException">One of the files is missing.</exception>
    /// <exception cref="InvalidDataException">One of the files is damaged, or isn't the expected model.</exception>
    public MiniLmEmbedder(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var model = Path.Combine(folder, ModelFile);
        var vocabulary = Path.Combine(folder, VocabularyFile);
        foreach (var file in new[] { model, vocabulary })
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"The search model file '{file}' does not exist. Get it with scripts/get-search-model.sh.", file);
            }
        }

        _tokenizer = Load(vocabulary, file =>
            BertTokenizer.Create(file, new BertOptions { LowerCaseBeforeTokenization = true, RemoveNonSpacingMarks = true }));

        // One thread, because hosts are small and a question takes a few milliseconds. Without the arena, memory used for a
        // long text is given back.
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1, EnableCpuMemArena = false };
        _session = Load(model, file => new InferenceSession(file, options));
        if (!Inputs.All(_session.InputMetadata.ContainsKey) || !_session.OutputMetadata.ContainsKey(Output))
        {
            _session.Dispose();
            throw Unusable(model, null);
        }
    }

    /// <summary>A little under the model's limit, so a passage that fits always keeps its last word.</summary>
    public int MaxTokens => TokenLimit - 8;

    public int CountTokens(string text) => Tokens(text).Count;

    public float[] Embed(string text)
    {
        var tokens = Tokens(text);
        var count = Math.Min(tokens.Count, TokenLimit);
        var ids = new long[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = tokens[i];
        }

        // A text that is cut short still has to end with the closing token.
        ids[^1] = tokens[^1];

        long[] shape = [1, count];
        using var idValues = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var mask = OrtValue.CreateTensorValueFromMemory(Enumerable.Repeat(1L, count).ToArray(), shape);
        using var types = OrtValue.CreateTensorValueFromMemory(new long[count], shape);
        using var run = new RunOptions();
        using var output = _session.Run(
            run, Inputs, [idValues, mask, types], [Output]);
        return Pool(output[0].GetTensorDataAsSpan<float>(), count);
    }

    public void Dispose() => _session.Dispose();

    private static T Load<T>(string file, Func<string, T> load)
    {
        try
        {
            return load(file);
        }

        // Each library has its own errors for a file it can't read, and the caller needs to know which file it is.
        catch (Exception ex) when (ex is not (OutOfMemoryException or DllNotFoundException or TypeInitializationException))
        {
            throw Unusable(file, ex);
        }
    }

    private static InvalidDataException Unusable(string file, Exception? cause) =>
        new($"The search model file '{file}' is damaged or isn't the expected one. Delete it and get it again with scripts/get-search-model.sh.", cause);

    private IReadOnlyList<int> Tokens(string text) =>
        _tokenizer.EncodeToIds(text, addSpecialTokens: true, considerPreTokenization: true, considerNormalization: true);

    /// <summary>The average of the tokens' vectors, scaled to length 1.</summary>
    private static float[] Pool(ReadOnlySpan<float> hidden, int tokens)
    {
        if (hidden.Length == 0 || hidden.Length % tokens != 0)
        {
            throw new InvalidDataException("The search model didn't return one vector for each token.");
        }

        var vector = new float[hidden.Length / tokens];
        for (var i = 0; i < hidden.Length; i++)
        {
            vector[i % vector.Length] += hidden[i];
        }

        var length = MathF.Sqrt(vector.Sum(v => v * v));
        if (!float.IsFinite(length) || length == 0)
        {
            throw new InvalidDataException("The search model returned an empty vector.");
        }

        return Array.ConvertAll(vector, v => v / length);
    }
}
