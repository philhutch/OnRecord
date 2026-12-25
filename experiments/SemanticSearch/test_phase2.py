import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path

import phase2


class ReviewTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.output = Path(scratch.name) / "answers.jsonl"
        self.grades = Path(scratch.name) / "grades.txt"
        lines = (phase2.HERE / "phase2.psv").read_text().splitlines()[1:]
        self.rows = [
            dict(Name=f"Q{i:02}", Group=line.split("|")[0], modelId="test-model", arm=arm,
                 Answer=f"Response {i}", hinted=arm != "baseline", searchMs=1, elapsedMs=20,
                 Usage=dict(ModelCalls=1, ToolCalls=["check_question"]), Failures=[],
                 Tokens=dict(InputTokens=10, OutputTokens=3, CacheReadTokens=0, CacheWriteTokens=5))
            for i, line in enumerate(lines, 1) for arm in phase2.ARMS
        ]

    def read(self, rows):
        self.output.write_text("".join(json.dumps(row) + "\n" for row in rows))
        return list(phase2.masked_rows(self.output))

    def test_masking_and_grade_round_trip(self):
        trial = self.read(self.rows)
        self.assertEqual(trial, self.read(reversed(self.rows)))
        self.assertNotEqual(trial, list(phase2.masked_rows(self.output, 137)))
        review = io.StringIO()
        with contextlib.redirect_stdout(review):
            phase2.blind(trial)
        for metadata in ("test-model", "baseline", "elapsedMs", "check_question", "hinted"):
            self.assertNotIn(metadata, review.getvalue())
        marks = dict(zip(phase2.ARMS, "UMFF"))
        self.grades.write_text("".join(
            name + " " + "".join(marks[row["arm"]] for row in answers) + "\n"
            for name, _, answers in trial))
        summary = io.StringIO()
        with contextlib.redirect_stdout(summary):
            phase2.score(trial, self.grades)
        self.assertIn("baseline {'useful': 60, 'unsupported': 0", summary.getvalue())
        self.assertIn("mini {'useful': 0, 'unsupported': 60", summary.getvalue())

    def test_rejects_partial_or_ambiguous_reviews(self):
        for rows in (self.rows[:-1], self.rows + self.rows[:1],
                     [dict(self.rows[0], modelId="other")] + self.rows[1:]):
            with self.assertRaises(ValueError):
                self.read(rows)
        trial = self.read(self.rows)
        for grades in ("Q01 UUUU", "Q01 UUUU\nQ01 UUUU", "Q01 UUU?"):
            self.grades.write_text(grades)
            with self.assertRaises(ValueError):
                phase2.score(trial, self.grades)
