#!/usr/bin/env bash
# Extract only data from the pinned LangChain4j distributions of Xenova's ONNX exports.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p artifacts
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
fetch() {
    local name="$1" artifact="langchain4j-embeddings-$2" sha="$3" version=1.25.0-beta35
    local url="https://repo.maven.apache.org/maven2/dev/langchain4j/$artifact/$version/$artifact-$version.jar"
    curl -fsSL --retry 2 "$url" -o "$temp/model.jar"
    echo "$sha  $temp/model.jar" | sha256sum --check
    unzip -p "$temp/model.jar" '*.onnx' > "$temp/$name.onnx"
    unzip -p "$temp/model.jar" '*tokenizer.json' | jq -r '.model.vocab | to_entries | sort_by(.value)[] | .key' > "$temp/$name.txt"
    mv "$temp/$name.onnx" "$temp/$name.txt" artifacts/
}
fetch mini all-minilm-l6-v2 bdd7aac13a90ab2b07a0d2be33b4f6a25855165b6e7206435811969d2e3d810e
fetch bge bge-small-en-v15 3795010bc8f461cf574694b711375bb937982e0a9d0d6bad1e9649fff2abbd12
