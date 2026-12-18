"""Tests for release.py. Run: python3 -m unittest discover -s scripts/release"""

import json
import os
import tempfile
import unittest

import release

SHA = "a" * 40
DIGEST = "sha256:" + "b" * 64


def pr(number, labels=(), body=""):
    return {"number": number, "title": f"PR {number}", "labels": list(labels), "body": body}


MIGRATION_BODY = """## Summary

- Renamed a setting.

## Migration

<!-- Breaking changes only: what a site must change. -->
Rename `Chat:Old` to `Chat:New` in your settings.

## Verification

- [x] tests
"""


class MigrationNoteTests(unittest.TestCase):
    def test_reads_the_section_up_to_the_next_heading(self):
        self.assertEqual(release.migration_note(MIGRATION_BODY), "Rename `Chat:Old` to `Chat:New` in your settings.")

    def test_template_comment_alone_is_empty(self):
        body = "## Migration\n\n<!-- Breaking changes only -->\n\n## Verification\n"
        self.assertEqual(release.migration_note(body), "")

    def test_missing_section_and_missing_body_are_empty(self):
        self.assertEqual(release.migration_note("## Summary\n\ntext"), "")
        self.assertEqual(release.migration_note(None), "")

    def test_heading_text_after_migration_and_windows_line_ends(self):
        body = "### Migration (breaking changes only)\r\nDo this.\r\n### Next\r\nNot this."
        self.assertEqual(release.migration_note(body), "Do this.")

    def test_comments_in_code_blocks_are_not_headings(self):
        body = (
            "## Migration\n"
            "Rename the field:\n"
            "```yaml\n"
            "# skills.yaml\n"
            "aliases: [csharp]\n"
            "```\n"
            "~~~~bash\n"
            "# rebuild\n"
            "~~~\n"
            "# still inside: a shorter fence doesn't close it\n"
            "~~~~\n"
            "Then rebuild.\n"
            "## Verification\n"
            "No.")
        note = release.migration_note(body)
        self.assertTrue(note.startswith("Rename the field:"))
        self.assertIn("# skills.yaml", note)
        self.assertIn("# still inside", note)
        self.assertTrue(note.endswith("Then rebuild."))

    def test_code_block_before_the_section_is_skipped(self):
        body = "## Summary\n```\n## Migration\nnot this\n```\n## Migration\nThis."
        self.assertEqual(release.migration_note(body), "This.")

    def test_a_heading_hidden_in_a_comment_does_not_count(self):
        body = "<!--\n## Migration\nRename the setting.\n-->\n"
        self.assertEqual(release.migration_note(body), "")
        self.assertEqual(release.migration_note("## Migration\n<!-- one line --> Visible. <!-- and\nmore -->Too."),
                         "Visible. \nToo.")

    def test_comment_examples_inside_a_code_block_stay(self):
        body = "## Migration\nAdd this to your template:\n```html\n<!-- onrecord:overview -->\n```\n## Next"
        self.assertEqual(release.migration_note(body),
                         "Add this to your template:\n```html\n<!-- onrecord:overview -->\n```")

    def test_deeper_headings_stay_inside_the_section(self):
        body = "## Migration\nIntro.\n### Settings\nRename it.\n## Verification\nNo."
        self.assertEqual(release.migration_note(body), "Intro.\n### Settings\nRename it.")


class VersionTests(unittest.TestCase):
    def test_minor_bump_is_breaking_before_one(self):
        self.assertTrue(release.is_breaking_bump("0.1.4", "0.2.0"))
        self.assertFalse(release.is_breaking_bump("0.1.4", "0.1.5"))
        self.assertTrue(release.is_breaking_bump("0.9.0", "1.0.0"))

    def test_major_bump_is_breaking_from_one(self):
        self.assertTrue(release.is_breaking_bump("1.4.0", "2.0.0"))
        self.assertFalse(release.is_breaking_bump("1.4.0", "1.5.0"))

    def test_bad_versions(self):
        for text in ("v1.0.0", "1.0", "01.0.0", ""):
            with self.assertRaises(ValueError):
                release.parse_version(text)


class ManifestTests(unittest.TestCase):
    def build(self, version="0.2.0", previous="0.1.0", prs=(), images=()):
        return release.build_manifest(version, SHA, "owner/repo", previous, list(prs), [], list(images))

    def test_breaking_release_carries_its_migration_notes(self):
        manifest = self.build(prs=[pr(9, ["breaking"], MIGRATION_BODY), pr(7, ["breaking"], MIGRATION_BODY), pr(8, ["bug"])])
        self.assertTrue(manifest["breaking"])
        self.assertEqual([m["pullRequest"] for m in manifest["migrations"]], [7, 9])
        self.assertEqual(manifest["migrations"][0],
                         {"pullRequest": 7, "title": "PR 7", "notes": "Rename `Chat:Old` to `Chat:New` in your settings."})
        self.assertEqual(manifest["pullRequests"], [7, 8, 9])
        self.assertEqual(manifest["tag"], "v0.2.0")

    def test_compatible_release_is_not_breaking(self):
        manifest = self.build(version="0.1.1", prs=[pr(8, ["enhancement"])])
        self.assertFalse(manifest["breaking"])
        self.assertEqual(manifest["migrations"], [])

    def test_breaking_label_needs_a_breaking_bump(self):
        with self.assertRaisesRegex(ValueError, "breaking version bump"):
            self.build(version="0.1.1", prs=[pr(7, ["breaking"], MIGRATION_BODY)])

    def test_breaking_label_needs_a_migration_note(self):
        with self.assertRaisesRegex(ValueError, "no Migration section"):
            self.build(prs=[pr(7, ["breaking"], "## Summary\n\nx")])

    def test_first_release_breaks_nothing(self):
        manifest = self.build(version="0.1.0", previous=None, prs=[pr(7, ["breaking"], "")])
        self.assertFalse(manifest["breaking"])
        self.assertIsNone(manifest["previousVersion"])

    def test_version_must_move_forward(self):
        with self.assertRaisesRegex(ValueError, "not newer"):
            self.build(version="0.1.0", previous="0.1.0")

    def test_images_are_pinned_by_digest(self):
        manifest = self.build(images=[f"mcp-server=ghcr.io/o/onrecord-mcp-server:v0.2.0@{DIGEST}"])
        self.assertEqual(manifest["images"], [{
            "name": "mcp-server",
            "reference": f"ghcr.io/o/onrecord-mcp-server:v0.2.0@{DIGEST}",
            "tag": "ghcr.io/o/onrecord-mcp-server:v0.2.0",
            "digest": DIGEST}])
        with self.assertRaises(ValueError):
            self.build(images=["mcp-server=ghcr.io/o/onrecord-mcp-server:v0.2.0"])

    def test_commit_must_be_a_full_sha(self):
        with self.assertRaises(ValueError):
            release.build_manifest("0.2.0", "abc123", "owner/repo", "0.1.0", [], [], [])


class AssetTests(unittest.TestCase):
    def test_manifest_round_trip_and_tampering(self):
        with tempfile.TemporaryDirectory() as folder:
            with open(os.path.join(folder, "tool.tar.gz"), "wb") as stream:
                stream.write(b"tool")
            with open(os.path.join(folder, release.MANIFEST_NAME), "w") as stream:
                stream.write("{}")  # an old manifest is never listed as an asset
            assets = release.list_assets(folder)
            self.assertEqual([asset["name"] for asset in assets], ["tool.tar.gz"])
            manifest = release.build_manifest("0.1.0", SHA, "owner/repo", None, [], assets, [])
            self.assertEqual(release.verify(json.loads(json.dumps(manifest)), folder), [])

            with open(os.path.join(folder, "tool.tar.gz"), "wb") as stream:
                stream.write(b"tooL")
            self.assertEqual(release.verify(manifest, folder), ["tool.tar.gz doesn't match its SHA-256 or size"])
            os.remove(os.path.join(folder, "tool.tar.gz"))
            self.assertEqual(release.verify(manifest, folder), ["tool.tar.gz is missing"])

    def test_empty_manifest_fails(self):
        with tempfile.TemporaryDirectory() as folder:
            manifest = release.build_manifest("0.1.0", SHA, "owner/repo", None, [], [], [])
            self.assertIn("the manifest lists no assets", release.verify(manifest, folder))


if __name__ == "__main__":
    unittest.main()
