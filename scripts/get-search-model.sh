#!/usr/bin/env bash
# Downloads the chat's search model (all-MiniLM-L6-v2, INT8, 22 MB) and checks that it is exactly the expected file.
#   scripts/get-search-model.sh [folder]     (default: search-model)
# The version and checksums are pinned here. See docs/search.md.
set -euo pipefail

folder="${1:-search-model}"
source="https://huggingface.co/Xenova/all-MiniLM-L6-v2/resolve/751bff37182d3f1213fa05d7196b954e230abad9"
model_sha=afdb6f1a0e45b715d0bb9b11772f032c399babd23bfc31fed1c170afc848bdb1
vocab_sha=07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3

is_expected() { # <file> <sha256>
  echo "$2  $1" | sha256sum --check --quiet
}

fetch() { # <url> <file> <sha256>
  if [ -f "$2" ]; then
    is_expected "$2" "$3" || { echo "error: $2 isn't the expected file. Delete it and try again." >&2; exit 1; }
    return
  fi
  # Checked before it gets its real name, so a bad download is fetched again next time.
  curl --fail --silent --show-error --location --retry 5 --retry-all-errors "$1" --output "$2.part"
  is_expected "$2.part" "$3" || { rm -f "$2.part"; echo "error: the download of $2 isn't the expected file. Try again." >&2; exit 1; }
  mv "$2.part" "$2"
}

mkdir -p "$folder"
fetch "$source/onnx/model_quantized.onnx" "$folder/model.onnx" "$model_sha"
fetch "$source/vocab.txt" "$folder/vocab.txt" "$vocab_sha"
echo "The search model is in $folder."
