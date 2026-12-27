"""python3 -m unittest discover tests. The Word and PDF tests need requirements.txt, and are skipped without it."""

import contextlib
import importlib.util
import io
import os
import tempfile
import unittest
import zipfile

import clients
import render_report


def has(module):
    return importlib.util.find_spec(module) is not None


class Report(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        with contextlib.redirect_stdout(io.StringIO()):
            self.xray, self.pains, _ = clients.client("hotels", self.dir.name)

    def render(self, kind, *args):
        with (
            contextlib.redirect_stdout(io.StringIO()),
            contextlib.redirect_stderr(io.StringIO()) as said,
        ):
            return render_report.main([self.dir.name, "--format", kind, *args]), said.getvalue()

    def read(self, kind):
        with open(os.path.join(self.dir.name, "report." + kind), "rb") as f:
            return f.read()

    def test_it_says_what_the_client_gets_and_what_not(self):
        self.assertEqual(self.render("md")[0], 0)
        text = self.read("md").decode("utf-8")
        for part in (
            "You get",
            "What you do not get",
            "The suite does not forecast",
            "3,120 EUR a year, your figure",
            "Αναφορά",
        ):
            self.assertIn(part, text)
        self.assertNotIn("@time", text)

    def test_headings_can_be_translated(self):
        self.pains["report"]["headings"] = {"summary": "Περίληψη"}
        clients.save(self.dir.name, "pains.json", self.pains)
        self.render("md")
        self.assertIn("## Περίληψη", self.read("md").decode("utf-8"))

    def test_it_stops_when_the_client_files_have_errors(self):
        self.pains["pains"][0]["answers"][0]["fields"] = ["no_such_field"]
        clients.save(self.dir.name, "pains.json", self.pains)
        code, said = self.render("md")
        self.assertEqual(code, 1)
        self.assertIn("no field no_such_field", said)
        self.assertFalse(os.path.exists(os.path.join(self.dir.name, "report.md")))

    @unittest.skipUnless(has("docx"), "python-docx is not installed")
    def test_word(self):
        self.assertEqual(self.render("docx")[0], 0)
        with zipfile.ZipFile(io.BytesIO(self.read("docx"))) as z:
            text = z.read("word/document.xml").decode("utf-8")
        self.assertIn("Αναφορά", text)
        self.assertIn("The suite does not forecast", text)

    @unittest.skipUnless(has("reportlab"), "reportlab is not installed")
    def test_pdf(self):
        self.assertEqual(self.render("pdf")[0], 0)
        self.assertTrue(self.read("pdf").startswith(b"%PDF"))


if __name__ == "__main__":
    unittest.main()
