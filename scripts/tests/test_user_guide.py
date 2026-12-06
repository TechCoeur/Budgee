"""Release guardrails for the public, versioned Budgee guide asset."""

import pathlib
import re
import unittest


ROOT = pathlib.Path(__file__).resolve().parents[2]
SOURCE = ROOT / "docs/user-guide/guide.md"
PDF = ROOT / "mobile/budgee_app/web/guide/Budgee-User-Guide.pdf"
VIEWER = ROOT / "mobile/budgee_app/lib/features/help/user_guide_screen.dart"


class UserGuideReleaseTests(unittest.TestCase):
    def test_versioned_pdf_is_public_web_asset(self):
        source = SOURCE.read_text()
        viewer = VIEWER.read_text()
        pdf = PDF.read_bytes()
        version = re.search(r"Version (\d+\.\d+\.\d+)", source)
        self.assertIsNotNone(version)
        self.assertIn(f"guideVersion = '{version.group(1)}'", viewer)
        self.assertIn("guide/Budgee-User-Guide.pdf", viewer)
        self.assertTrue(pdf.startswith(b"%PDF-"))
        self.assertIn(b"/Subtype /Link", pdf)  # Clickable contents entries.
        self.assertIn(b"/Type /Page", pdf)
        self.assertGreater(len(pdf), 20_000)

    def test_source_avoids_private_or_native_app_claims(self):
        source = SOURCE.read_text()
        self.assertNotIn("@gmail.com", source)
        self.assertIn("fictional examples", source)
        self.assertIn("no native app", source)
        self.assertIn("Troubleshooting", source)


if __name__ == "__main__":
    unittest.main()
