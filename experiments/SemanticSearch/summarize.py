"""Compare complete paired replays, keeping unaffected questions separate."""
import json
import math
import sys
from pathlib import Path


def summarize(rows):
    pairs = {}
    for row in rows:
        key = row["Name"], row["repetition"]
        pair = pairs.setdefault(key, {})
        if row["enabled"] in pair:
            raise ValueError(f"Duplicate arm for {key}")
        pair[row["enabled"]] = row
    if len(pairs) != 24 or any(set(p) != {True, False} for p in pairs.values()):
        raise ValueError("Expected 12 questions twice, each with both arms")

    print("## Paired chat replay\n")
    print("The hints subset compares the same questions and repetitions in both arms.")
    print("Input includes cache reads and writes. Latency includes local retrieval.\n")
    print("| Subset | Arm | Passed | Calls | Tools | Input | Cache read | Cache write | Output | p50 ms | p95 ms |")
    print("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |")
    for subset in ("All", "Hints"):
        for enabled in (False, True):
            samples = [p[enabled] for p in pairs.values() if subset == "All" or p[True]["hinted"]]
            if not samples:
                continue
            calls = sum(s["Usage"]["ModelCalls"] for s in samples)
            tools = sum(len(s["Usage"]["ToolCalls"]) for s in samples)
            counts = [sum(s["Tokens"][name] for s in samples) for name in
                      ("InputTokens", "CacheReadTokens", "CacheWriteTokens", "OutputTokens")]
            passed = sum(s["Passed"] for s in samples)
            elapsed = sorted(s["elapsedMs"] for s in samples)
            times = [round(elapsed[math.ceil(len(elapsed) * p) - 1]) for p in (.50, .95)]
            values = [subset, "Search" if enabled else "Baseline", f"{passed}/{len(samples)}",
                      calls, tools, *counts, *times]
            print("| " + " | ".join(map(str, values)) + " |")

    print("\n### Cases that missed an automated check\n")
    for row in rows:
        if not row["Passed"]:
            arm = "Search" if row["enabled"] else "Baseline"
            print(f"- {arm}, repetition {row['repetition'] + 1}, {row['Name']}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python3 summarize.py replay.jsonl")
    summarize([json.loads(line) for line in Path(sys.argv[1]).read_text().splitlines()])
