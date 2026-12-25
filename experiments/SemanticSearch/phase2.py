"""Mask the four methods for review, then join a completed score sheet to usage."""
import json
import math
import random
import sys
from pathlib import Path

ARMS = ("baseline", "words", "mini", "bge")
HERE = Path(__file__).parent


def masked_rows(path):
    questions = (HERE / "phase2.psv").read_text().splitlines()[1:]
    expected = {f"Q{i:02}": line.split("|") for i, line in enumerate(questions, 1)}
    rows = {q: {} for q in expected}
    models = set()
    for line in Path(path).read_text().splitlines():
        item = json.loads(line)
        name, arm = item["Name"], item["arm"]
        models.add(item["modelId"])
        if (name not in rows or arm not in ARMS or arm in rows[name] or
                item["Group"] != expected[name][0] or not item["Answer"]):
            raise ValueError(f"Unexpected or duplicate answer for {name}/{arm}")
        rows[name][arm] = item
    if len(models) != 1 or any(len(group) != 4 for group in rows.values()):
        raise ValueError("Expected a single model and all 240 answers")
    # Repeatable independent permutations per question, regardless of completion order.
    rng = random.Random(134)
    for name, group in rows.items():
        yield name, expected[name], [group[a] for a in rng.sample(ARMS, len(ARMS))]


def blind(trial):
    for name, (_, question, facts), answers in trial:
        print(name, question, " / ", facts)
        for label, row in zip("ABCD", answers):
            print(label, " ".join(row["Answer"].split()))


def score(trial, path):
    labels = {}
    for line in Path(path).read_text().splitlines():
        name, marks = line.split()
        if name in labels or len(marks) != 4 or set(marks) - set("UMF"):
            raise ValueError(f"Invalid grade for {name}")
        labels[name] = marks
    if labels.keys() != {name for name, _, _ in trial}:
        raise ValueError("Grade every question exactly once")
    by_arm = {arm: [] for arm in ARMS}
    for name, _, answers in trial:
        for mark, row in zip(labels[name], answers):
            by_arm[row["arm"]].append(dict(row, mark=mark))
    for arm, rows in by_arm.items():
        def percentile(field, p):
            return round(sorted(r[field] for r in rows)[math.ceil(p * len(rows)) - 1], 2)

        inputs, reads, writes, outputs = (
            sum(r["Tokens"][key] for r in rows)
            for key in ("InputTokens", "CacheReadTokens", "CacheWriteTokens", "OutputTokens"))
        print(arm, dict(
            useful=sum(r["mark"] == "U" for r in rows),
            unsupported=sum(r["mark"] == "F" for r in rows),
            hints=sum(r["hinted"] for r in rows),
            calls=sum(r["Usage"]["ModelCalls"] for r in rows),
            tools=sum(len(r["Usage"]["ToolCalls"]) for r in rows),
            search95=percentile("searchMs", .95),
            p50=percentile("elapsedMs", .50), p95=percentile("elapsedMs", .95),
            inputs=inputs, reads=reads, writes=writes, outputs=outputs,
            checks_failed=sum(bool(r["Failures"]) for r in rows)))
        print("  Useful by group", {
            g: sum(r["mark"] == "U" for r in rows if r["Group"] == g)
            for g in dict.fromkeys(r["Group"] for r in rows)})
        for group in (True, False):
            pairs = [(b["mark"] == "U", r["mark"] == "U")
                     for b, r in zip(by_arm["baseline"], rows) if r["hinted"] == group]
            print("  With hints" if group else "  Without hints", len(pairs),
                  "gains", pairs.count((False, True)), "losses", pairs.count((True, False)))


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "blind":
        blind(list(masked_rows(sys.argv[2])))
    elif len(sys.argv) == 4 and sys.argv[1] == "score":
        score(list(masked_rows(sys.argv[2])), sys.argv[3])
    else:
        sys.exit("Usage: phase2.py blind FILE.jsonl | phase2.py score FILE.jsonl GRADES")
