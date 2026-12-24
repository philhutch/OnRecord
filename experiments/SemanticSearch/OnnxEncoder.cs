using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;

namespace OnRecord.Infrastructure.SemanticSearch;

internal sealed class OnnxEncoder : IDisposable
{
    private readonly BertTokenizer _tokenizer;
    private readonly InferenceSession _session;
    private readonly bool _bge;

    public static OnnxEncoder? TryLoad(string name)
    {
        try
        {
            return new OnnxEncoder(name);
        }
        catch (Exception error) when (error is IOException or OnnxRuntimeException or DllNotFoundException)
        {
            Console.Error.WriteLine($"Using baseline after model load failure: {error.GetType().Name}");
            return null;
        }
    }

    public OnnxEncoder(string name)
    {
        _bge = name == "bge";
        _tokenizer = BertTokenizer.Create($"artifacts/{name}.txt", new BertOptions
        {
            LowerCaseBeforeTokenization = true,
            ApplyBasicTokenization = true,
            RemoveNonSpacingMarks = true
        });
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        _session = new InferenceSession($"artifacts/{name}.onnx", options);
    }

    public float[] Encode(string text, bool query)
    {
        if (query && _bge)
        {
            text = "Represent this sentence for searching relevant passages: " + text;
        }

        var tokens = _tokenizer.EncodeToIds(text, addSpecialTokens: true, considerPreTokenization: true, considerNormalization: true);
        if (tokens.Count > (_bge ? 512 : 128))
        {
            throw new InvalidDataException("Split the input before embedding it. Truncation would invalidate the benchmark.");
        }

        // One sequence, no padding. MiniLM averages every unmasked token. BGE uses CLS.
        long[] shape = [1, tokens.Count];
        using var ids = OrtValue.CreateTensorValueFromMemory(tokens.Select(id => (long)id).ToArray(), shape);
        using var mask = OrtValue.CreateTensorValueFromMemory(Enumerable.Repeat(1L, tokens.Count).ToArray(), shape);
        using var types = OrtValue.CreateTensorValueFromMemory(new long[tokens.Count], shape);
        using var run = new RunOptions();
        using var output = _session.Run(run, new Dictionary<string, OrtValue>
        {
            ["input_ids"] = ids, ["attention_mask"] = mask, ["token_type_ids"] = types
        }, ["last_hidden_state"]);
        var hidden = output[0].GetTensorDataAsSpan<float>();
        const int width = 384;
        if (hidden.Length != width * tokens.Count)
        {
            throw new InvalidDataException("Unexpected encoder output shape.");
        }
        var vector = new float[width];
        int count = _bge ? 1 : tokens.Count;
        for (int token = 0; token < count; token++)
        {
            for (int i = 0; i < width; i++)
            {
                vector[i] += hidden[token * width + i] / count;
            }
        }

        float norm = MathF.Sqrt(vector.Sum(x => x * x));
        if (!float.IsFinite(norm) || norm == 0)
        {
            throw new InvalidDataException("Invalid embedding.");
        }
        for (int i = 0; i < width; i++)
        {
            vector[i] /= norm;
        }
        return vector;
    }

    public void Dispose() => _session.Dispose();
}
