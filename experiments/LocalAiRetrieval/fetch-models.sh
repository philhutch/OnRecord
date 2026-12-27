#!/usr/bin/env bash
# Fetches ONNX models (INT8 quantized for the proposed two-stage pipeline, plus FP32 controls
# matching Codex's #137 benchmark) from Hugging Face Xenova exports.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p artifacts

fetch_hf() {
    local name="$1" repo="$2" onnx_file="$3"
    local base="https://huggingface.co/$repo/resolve/main"
    if [[ ! -f "artifacts/$name.onnx" ]]; then
        echo "Downloading $name ($repo/$onnx_file)..."
        curl -fsSL --retry 2 "$base/$onnx_file" -o "artifacts/$name.onnx.tmp"
        mv "artifacts/$name.onnx.tmp" "artifacts/$name.onnx"
    fi
    if [[ ! -f "artifacts/$name.vocab.txt" ]]; then
        echo "Downloading $name vocab ($repo/vocab.txt)..."
        curl -fsSL --retry 2 "$base/vocab.txt" -o "artifacts/$name.vocab.txt.tmp"
        mv "artifacts/$name.vocab.txt.tmp" "artifacts/$name.vocab.txt"
    fi
}

# Proposed INT8 quantized models (~43 MB combined for L6 pair, ~53 MB for L12 pair)
fetch_hf mini-int8        Xenova/all-MiniLM-L6-v2        onnx/model_quantized.onnx
fetch_hf bge-int8         Xenova/bge-small-en-v1.5       onnx/model_quantized.onnx
fetch_hf rerank-l6-int8   Xenova/ms-marco-MiniLM-L-6-v2  onnx/model_quantized.onnx
fetch_hf rerank-l12-int8  Xenova/ms-marco-MiniLM-L-12-v2 onnx/model_quantized.onnx

# FP32 controls matching Codex's #137 baselines
fetch_hf mini-fp32        Xenova/all-MiniLM-L6-v2        onnx/model.onnx
fetch_hf bge-fp32         Xenova/bge-small-en-v1.5       onnx/model.onnx

ls -lh artifacts/*.onnx
