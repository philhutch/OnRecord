using System.Numerics.Tensors;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;

namespace OnRecord.LocalAi;

internal enum PoolingMode
{
    Mean,
    Cls,
}

internal sealed record BiEncoderSpec(
    string Name,
    string OnnxPath,
    string VocabPath,
    PoolingMode Pooling,
    int MaxTokens,
    string? QueryPrefix = null);

/// <summary>
/// Local ONNX bi-encoder (supports INT8 quantized and FP32 MiniLM/BGE models).
/// Uses SIMD-accelerated <see cref="TensorPrimitives"/> for L2 normalization and cosine similarity, and cleanly
/// caps over-long inputs instead of crashing.
/// </summary>
internal sealed class OnnxBiEncoder : IDisposable
{
    private readonly BiEncoderSpec _spec;
    private readonly BertTokenizer _tokenizer;
    private readonly InferenceSession _session;
    private readonly string _outputName;
    private readonly bool _needsTokenTypeIds;

    public string Name => _spec.Name;

    public static OnnxBiEncoder? TryLoad(BiEncoderSpec spec)
    {
        if (!File.Exists(spec.OnnxPath) || !File.Exists(spec.VocabPath))
        {
            return null;
        }

        try
        {
            return new OnnxBiEncoder(spec);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or OnnxRuntimeException or DllNotFoundException)
        {
            Console.Error.WriteLine($"Falling back after bi-encoder load failure ({spec.Name}): {ex.GetType().Name}");
            return null;
        }
    }

    public OnnxBiEncoder(BiEncoderSpec spec)
    {
        _spec = spec;
        _tokenizer = BertTokenizer.Create(spec.VocabPath, new BertOptions
        {
            LowerCaseBeforeTokenization = true,
            ApplyBasicTokenization = true,
            RemoveNonSpacingMarks = true,
        });
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        _session = new InferenceSession(spec.OnnxPath, options);
        _outputName = _session.OutputMetadata.Keys.First();
        _needsTokenTypeIds = _session.InputMetadata.ContainsKey("token_type_ids");
    }

    /// <summary>Exact BERT WordPiece token count including <c>[CLS]</c> and <c>[SEP]</c>.</summary>
    public int CountTokens(string text) =>
        _tokenizer.EncodeToIds(text, addSpecialTokens: true, considerPreTokenization: true, considerNormalization: true).Count;

    public float[] Encode(string text, bool isQuery)
    {
        var input = isQuery && _spec.QueryPrefix is not null ? _spec.QueryPrefix + text : text;
        var rawTokens = _tokenizer.EncodeToIds(
            input,
            addSpecialTokens: true,
            considerPreTokenization: true,
            considerNormalization: true);

        int count = rawTokens.Count;
        long[] idsArray;
        if (count <= _spec.MaxTokens)
        {
            idsArray = new long[count];
            for (var i = 0; i < count; i++)
            {
                idsArray[i] = rawTokens[i];
            }
        }
        else
        {
            // Keep [CLS], first (MaxTokens - 2) content tokens, and trailing [SEP] so long passages never crash.
            count = _spec.MaxTokens;
            idsArray = new long[count];
            for (var i = 0; i < count - 1; i++)
            {
                idsArray[i] = rawTokens[i];
            }

            idsArray[count - 1] = rawTokens[^1];
        }

        long[] shape = [1, count];
        var maskArray = new long[count];
        Array.Fill(maskArray, 1L);

        using var ids = OrtValue.CreateTensorValueFromMemory(idsArray, shape);
        using var mask = OrtValue.CreateTensorValueFromMemory(maskArray, shape);
        OrtValue? types = _needsTokenTypeIds
            ? OrtValue.CreateTensorValueFromMemory(new long[count], shape)
            : null;

        try
        {
            var inputs = new Dictionary<string, OrtValue>
            {
                ["input_ids"] = ids,
                ["attention_mask"] = mask,
            };
            if (types is not null)
            {
                inputs["token_type_ids"] = types;
            }

            using var runOptions = new RunOptions();
            using var output = _session.Run(runOptions, inputs, [_outputName]);
            var hidden = output[0].GetTensorDataAsSpan<float>();
            int width = hidden.Length / count;
            if (width <= 0 || hidden.Length != width * count)
            {
                throw new InvalidDataException($"Unexpected bi-encoder output shape ({hidden.Length} floats for {count} tokens).");
            }

            var vector = new float[width];
            int poolTokens = _spec.Pooling == PoolingMode.Cls ? 1 : count;
            float inv = 1f / poolTokens;
            for (var t = 0; t < poolTokens; t++)
            {
                var slice = hidden.Slice(t * width, width);
                for (var i = 0; i < width; i++)
                {
                    vector[i] += slice[i] * inv;
                }
            }

            var norm = TensorPrimitives.Norm(vector);
            if (!float.IsFinite(norm) || norm <= 0f)
            {
                throw new InvalidDataException("Bi-encoder produced a zero or non-finite embedding.");
            }

            TensorPrimitives.Divide(vector, norm, vector);
            return vector;
        }
        finally
        {
            types?.Dispose();
        }
    }

    public void Dispose() => _session.Dispose();
}

/// <summary>
/// In-memory dense passage index backed by an <see cref="OnnxBiEncoder"/> and SIMD cosine similarity.
/// </summary>
internal sealed class DensePassageIndex : IRecordRetriever
{
    private readonly OnnxBiEncoder _encoder;
    private readonly RecordPassage[] _passages;
    private readonly float[][] _vectors;

    public string Name { get; }

    public DensePassageIndex(RecordPassage[] passages, OnnxBiEncoder encoder, string? name = null)
    {
        _passages = passages;
        _encoder = encoder;
        Name = name ?? encoder.Name;
        _vectors = passages.Select(p => encoder.Encode(p.Text, isQuery: false)).ToArray();
    }

    public IReadOnlyList<(int PassageIndex, float Score)> SearchPassages(string query, int limit)
    {
        var q = _encoder.Encode(query, isQuery: true);
        var scored = new (int Index, float Score)[_passages.Length];
        for (var i = 0; i < _passages.Length; i++)
        {
            scored[i] = (i, TensorPrimitives.Dot(q, _vectors[i]));
        }

        return scored
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => _passages[x.Index].Id, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();
    }

    public IReadOnlyList<RetrievalLead> Search(string query, int limit) =>
        SearchPassages(query, _passages.Length)
            .Select(x => new RetrievalLead(_passages[x.PassageIndex].Kind, _passages[x.PassageIndex].Id, x.Score))
            .DistinctBy(h => (h.Kind, h.Id))
            .Take(limit)
            .ToArray();
}
