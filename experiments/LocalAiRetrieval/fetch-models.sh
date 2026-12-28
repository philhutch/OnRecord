#!/usr/bin/env bash
# Fetches pinned ONNX exports and WordPiece vocabularies from Hugging Face and verifies SHA-256 checksums.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p artifacts

VOCAB_SHA="07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3"

fetch_hf() {
    local name="$1" repo="$2" rev="$3" onnx_file="$4" onnx_sha="$5"
    local base="https://huggingface.co/$repo/resolve/$rev"

    if [[ ! -f "artifacts/$name.onnx" ]]; then
        echo "Downloading $name ($repo@$rev/$onnx_file)..."
        curl -fsSL --retry 2 "$base/$onnx_file" -o "artifacts/$name.onnx.tmp"
        echo "$onnx_sha  artifacts/$name.onnx.tmp" | sha256sum --check --quiet
        mv "artifacts/$name.onnx.tmp" "artifacts/$name.onnx"
    else
        echo "$onnx_sha  artifacts/$name.onnx" | sha256sum --check --quiet
    fi

    if [[ ! -f "artifacts/$name.vocab.txt" ]]; then
        echo "Downloading $name vocab ($repo@$rev/vocab.txt)..."
        curl -fsSL --retry 2 "$base/vocab.txt" -o "artifacts/$name.vocab.txt.tmp"
        echo "$VOCAB_SHA  artifacts/$name.vocab.txt.tmp" | sha256sum --check --quiet
        mv "artifacts/$name.vocab.txt.tmp" "artifacts/$name.vocab.txt"
    else
        echo "$VOCAB_SHA  artifacts/$name.vocab.txt" | sha256sum --check --quiet
    fi
}

# Quantized INT8 models
fetch_hf mini-int8       Xenova/all-MiniLM-L6-v2        751bff37182d3f1213fa05d7196b954e230abad9 onnx/model_quantized.onnx afdb6f1a0e45b715d0bb9b11772f032c399babd23bfc31fed1c170afc848bdb1
fetch_hf bge-int8        Xenova/bge-small-en-v1.5       ea104dacec62c0de699686887e3f920caeb4f3e3 onnx/model_quantized.onnx 6c9c6101a956d62dfb5e7190c538226c0c5bb9cb27b651234b6df063ee7dbfe4
fetch_hf rerank-l6-int8  Xenova/ms-marco-MiniLM-L-6-v2  a09144355adeed5f58c8ed011d209bf8ee5a1fec onnx/model_quantized.onnx e9d8ebf845c413e981c175bfe49a3bfa9b3dcce2a3ba54875ee5df5a58639fbe
fetch_hf rerank-l12-int8 Xenova/ms-marco-MiniLM-L-12-v2 42a4a787e30451cf9dbd09080c2a5b8dde332c1e onnx/model_quantized.onnx c5551b3e446396364913c5ad79e9c8411a76d26523b7d87232052ae6c0d0c7fd

# FP32 baseline models (matching #137)
fetch_hf mini-fp32       Xenova/all-MiniLM-L6-v2        751bff37182d3f1213fa05d7196b954e230abad9 onnx/model.onnx           759c3cd2b7fe7e93933ad23c4c9181b7396442a2ed746ec7c1d46192c469c46e
fetch_hf bge-fp32        Xenova/bge-small-en-v1.5       ea104dacec62c0de699686887e3f920caeb4f3e3 onnx/model.onnx           828e1496d7fabb79cfa4dcd84fa38625c0d3d21da474a00f08db0f559940cf35

ls -lh artifacts/*.onnx
