using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;

namespace OnRecord.LocalAi;

internal sealed record CrossEncoderSpec(
    string Name,
    string OnnxPath,
    string VocabPath,
    int MaxTokens = 256);

/// <summary>
/// Local ONNX Cross-Encoder reranker (for example <c>ms-marco-MiniLM-L-6-v2</c> INT8, ~23 MB).
/// Feeds <c>[CLS] query [SEP] passage [SEP]</c> jointly through full self-attention and returns a calibrated
/// relevance score <c>sigmoid(logit)</c> in (0, 1).
/// </summary>
internal sealed class OnnxCrossEncoder : IDisposable
{
    private readonly CrossEncoderSpec _spec;
    private readonly BertTokenizer _tokenizer;
    private readonly InferenceSession _session;
    private readonly string _outputName;
    private readonly bool _needsTokenTypeIds;
    private readonly int _clsId;
    private readonly int _sepId;

    public string Name => _spec.Name;

    public static OnnxCrossEncoder? TryLoad(CrossEncoderSpec spec)
    {
        if (!File.Exists(spec.OnnxPath) || !File.Exists(spec.VocabPath))
        {
            return null;
        }

        try
        {
            return new OnnxCrossEncoder(spec);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or OnnxRuntimeException or DllNotFoundException)
        {
            Console.Error.WriteLine($"Falling back after cross-encoder load failure ({spec.Name}): {ex.GetType().Name}");
            return null;
        }
    }

    public OnnxCrossEncoder(CrossEncoderSpec spec)
    {
        _spec = spec;
        _tokenizer = BertTokenizer.Create(spec.VocabPath, new BertOptions
        {
            LowerCaseBeforeTokenization = true,
            ApplyBasicTokenization = true,
            RemoveNonSpacingMarks = true,
        });
        _clsId = _tokenizer.ClassificationTokenId;
        _sepId = _tokenizer.SeparatorTokenId;

        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        _session = new InferenceSession(spec.OnnxPath, options);
        _outputName = _session.OutputMetadata.Keys.First();
        _needsTokenTypeIds = _session.InputMetadata.ContainsKey("token_type_ids");
    }

    /// <summary>
    /// Linearly maps MS MARCO logits from [-12, +12] into [0, 1], preserving full calibration resolution where
    /// raw sigmoid compresses negative logits below 0.01.
    /// </summary>
    public static float NormalizeLogit(float logit) => Math.Clamp((logit + 12f) / 24f, 0f, 1f);

    /// <summary>
    /// Scores one (query, passage) pair and returns the normalized logit in [0, 1].
    /// </summary>
    public float ScoreNormalized(string query, string passage) => NormalizeLogit(ScoreLogit(query, passage));

    /// <summary>
    /// Scores a batch of passages against the same query in one batched ONNX forward pass,
    /// returning linearly normalized logits in [0, 1].
    /// </summary>
    public float[] ScoreBatchNormalized(string query, IReadOnlyList<string> passages)
    {
        if (passages.Count == 0)
        {
            return [];
        }

        if (passages.Count == 1)
        {
            return [ScoreNormalized(query, passages[0])];
        }

        var qIds = _tokenizer.EncodeToIds(query, addSpecialTokens: false, considerPreTokenization: true, considerNormalization: true);
        int maxQuery = Math.Min(qIds.Count, _spec.MaxTokens / 3);

        var pairs = new (long[] Ids, long[] Types, int Length)[passages.Count];
        int maxLen = 0;

        for (var p = 0; p < passages.Count; p++)
        {
            var dIds = _tokenizer.EncodeToIds(passages[p], addSpecialTokens: false, considerPreTokenization: true, considerNormalization: true);
            int maxDoc = Math.Max(1, _spec.MaxTokens - maxQuery - 3);
            int docLen = Math.Min(dIds.Count, maxDoc);
            int total = maxQuery + docLen + 3;

            var ids = new long[total];
            var types = new long[total];
            int pos = 0;
            ids[pos] = _clsId;
            types[pos++] = 0;
            for (var i = 0; i < maxQuery; i++)
            {
                ids[pos] = qIds[i];
                types[pos++] = 0;
            }

            ids[pos] = _sepId;
            types[pos++] = 0;
            for (var i = 0; i < docLen; i++)
            {
                ids[pos] = dIds[i];
                types[pos++] = 1;
            }

            ids[pos] = _sepId;
            types[pos++] = 1;

            pairs[p] = (ids, types, total);
            if (total > maxLen)
            {
                maxLen = total;
            }
        }

        int batch = passages.Count;
        var flatIds = new long[batch * maxLen];
        var flatMask = new long[batch * maxLen];
        var flatTypes = new long[batch * maxLen];

        for (var b = 0; b < batch; b++)
        {
            var (ids, types, len) = pairs[b];
            int row = b * maxLen;
            Array.Copy(ids, 0, flatIds, row, len);
            Array.Copy(types, 0, flatTypes, row, len);
            Array.Fill(flatMask, 1L, row, len);
        }

        long[] shape = [batch, maxLen];
        using var idsTensor = OrtValue.CreateTensorValueFromMemory(flatIds, shape);
        using var maskTensor = OrtValue.CreateTensorValueFromMemory(flatMask, shape);
        OrtValue? typesTensor = _needsTokenTypeIds
            ? OrtValue.CreateTensorValueFromMemory(flatTypes, shape)
            : null;

        try
        {
            var inputs = new Dictionary<string, OrtValue>
            {
                ["input_ids"] = idsTensor,
                ["attention_mask"] = maskTensor,
            };
            if (typesTensor is not null)
            {
                inputs["token_type_ids"] = typesTensor;
            }

            using var runOptions = new RunOptions();
            using var output = _session.Run(runOptions, inputs, [_outputName]);
            var logits = output[0].GetTensorDataAsSpan<float>();
            int stride = logits.Length / batch;
            var scores = new float[batch];
            for (var b = 0; b < batch; b++)
            {
                // Single-logit MS MARCO models have stride 1; two-class models take class-1 logit.
                float logit = stride == 1 ? logits[b] : logits[b * stride + 1];
                scores[b] = NormalizeLogit(logit);
            }

            return scores;
        }
        finally
        {
            typesTensor?.Dispose();
        }
    }

    public float ScoreLogit(string query, string passage)
    {
        var qIds = _tokenizer.EncodeToIds(query, addSpecialTokens: false, considerPreTokenization: true, considerNormalization: true);
        var dIds = _tokenizer.EncodeToIds(passage, addSpecialTokens: false, considerPreTokenization: true, considerNormalization: true);
        int maxQuery = Math.Min(qIds.Count, _spec.MaxTokens / 3);
        int docLen = Math.Min(dIds.Count, Math.Max(1, _spec.MaxTokens - maxQuery - 3));
        int total = maxQuery + docLen + 3;

        var ids = new long[total];
        var mask = new long[total];
        var types = new long[total];
        Array.Fill(mask, 1L);

        int pos = 0;
        ids[pos] = _clsId;
        types[pos++] = 0;
        for (var i = 0; i < maxQuery; i++)
        {
            ids[pos] = qIds[i];
            types[pos++] = 0;
        }

        ids[pos] = _sepId;
        types[pos++] = 0;
        for (var i = 0; i < docLen; i++)
        {
            ids[pos] = dIds[i];
            types[pos++] = 1;
        }

        ids[pos] = _sepId;
        types[pos++] = 1;

        long[] shape = [1, total];
        using var idsTensor = OrtValue.CreateTensorValueFromMemory(ids, shape);
        using var maskTensor = OrtValue.CreateTensorValueFromMemory(mask, shape);
        OrtValue? typesTensor = _needsTokenTypeIds
            ? OrtValue.CreateTensorValueFromMemory(types, shape)
            : null;

        try
        {
            var inputs = new Dictionary<string, OrtValue>
            {
                ["input_ids"] = idsTensor,
                ["attention_mask"] = maskTensor,
            };
            if (typesTensor is not null)
            {
                inputs["token_type_ids"] = typesTensor;
            }

            using var runOptions = new RunOptions();
            using var output = _session.Run(runOptions, inputs, [_outputName]);
            var logits = output[0].GetTensorDataAsSpan<float>();
            return logits.Length == 1 ? logits[0] : logits[1];
        }
        finally
        {
            typesTensor?.Dispose();
        }
    }

    public void Dispose() => _session.Dispose();
}
