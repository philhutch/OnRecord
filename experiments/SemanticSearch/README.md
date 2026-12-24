# Local experience search experiment

See [findings and limitations](../../docs/semantic-search.md). Run from this directory with the .NET 10 SDK. The experiment and tests are outside the solution so ordinary site builds need no ONNX packages or model downloads.

```sh
dotnet test ../SemanticSearch.Tests -c Release
dotnet build -c Release
./fetch-models.sh
for mode in keywords words mini bge; do
  dotnet run -c Release --no-build -- "$mode" dev
  dotnet run -c Release --no-build -- "$mode" test
done
dotnet run -c Release --no-build -- mini chat
```

The download script needs Bash, curl, sha256sum, unzip and jq. It checks pinned Maven Central archives from LangChain4j 1.25.0-beta35 before extracting Xenova FP32 weights and the matching vocabulary. It runs no Java code. Model files and result JSON stay in ignored `artifacts/`. The two non-neural modes run without the script.

| Mode | Original model and licence | Encoding |
| --- | --- | --- |
| mini | [all-MiniLM-L6-v2](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2), Apache 2.0 | Mean pooling, 128-token export limit |
| bge | [bge-small-en-v1.5](https://huggingface.co/BAAI/bge-small-en-v1.5), MIT | CLS pooling, retrieval prefix on queries only, 512 tokens |

Both use ONNX Runtime 1.32.0, Microsoft.ML.Tokenizers 3.0.0, uncased BERT WordPiece with CLS/SEP, one unpadded input and L2 normalization. Overlong inputs fail the benchmark instead of being silently clipped. Each result file contains ranked candidates, expected sources and unchanged direct results. The test run fits both cutoffs on development cases before scoring the held-out lines. Keep future tuning separate from these published results.

## Chat replay

The `chat` command previews the extra lookup hints locally. Missing model files cause a warning and an ordinary chat preview. Retrieval benchmarks and paid comparisons fail on missing models to prevent misleading comparisons.

Only the following optional command spends provider credits. It sends the fictional chat fixture and published examples through OnRecord's Anthropic adapter. Use a test environment with `ANTHROPIC_API_KEY` configured and set a model ID and total token budget explicitly.

```sh
dotnet run -c Release --no-build -- mini chat --live "$MODEL_ID" "$TOKEN_BUDGET"
```

The run uses [12 questions](chat.yaml), including the six related-work scenarios from #136. The baseline is this checkout's chat implementation with default options. Pin the checkout, model ID and settings when reproducing a deployed version. Each question starts a new conversation. The run alternates baseline and augmented order across two repetitions, giving 48 rows. Both arms share one run budget. Hints go through the existing extra-instructions hook so reservations include them and the model still has to use tools. Chat sees only published leads, never evaluation labels or scores.

Compare complete pairs in `artifacts/*-chat-*.jsonl` by name and repetition. Check `hinted` to see whether the intervention fired. Inspect answers for unsupported claims and compare `elapsedMs`, model calls, tool calls and usage. For pricing, subtract cache reads and writes from total input before charging ordinary input rates, then add cache reads, writes and output at their respective rates. A stopped run may have incomplete pairs. The local tests use a fake provider and make no paid calls.

### GitHub Actions

The manual **Live eval** workflow defaults to the existing standard suite. On a branch containing this experiment, select `mini`, `bge` or `words` in **comparison**, leave **only** empty and choose the provider model and token budget. This spends Anthropic credits. The paired job builds, tests and checks the selected method before passing the repository secret to the replay step alone. It uploads only the fictional replay JSONL. A successful job means all pairs ran. Read the answer checks in the summary and review the artifact before drawing conclusions.

Recreate the summary locally with `python3 summarize.py path/to/replay.jsonl`. The hints subset compares the same question and repetition across both arms, even when the baseline has no hints.
