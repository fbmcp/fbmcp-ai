"""python3 -m unittest discover tests"""

import contextlib
import gzip
import io
import json
import os
import tempfile
import unittest
import zipfile

import clients
import profile_data


def run(folder, files, *args):
    paths = []
    for name, data in files.items():
        path = os.path.join(folder, name)
        with open(path, "wb") as f:
            f.write(data if isinstance(data, bytes) else data.encode("utf-8"))
        paths.append(path)
    out = os.path.join(folder, "p.json")
    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
        code = profile_data.run([*paths, "--out", out, *args])
    with open(out, encoding="utf-8") as f:
        return code, json.load(f)


class MessyExports(unittest.TestCase):
    def test_every_planted_problem_is_found_and_nothing_personal_comes_out(self):
        for sector in clients.SECTORS:
            with (
                self.subTest(sector),
                tempfile.TemporaryDirectory() as folder,
                contextlib.redirect_stdout(io.StringIO()) as said,
            ):
                want, got = clients.planted(sector), clients.profile(sector, folder)
                found = {i["code"] for d in got["datasets"] for i in d["issues"]}
                self.assertEqual(set(want["issues"]) - found, set(), "not found")
                personal = {
                    c["name"]
                    for d in got["datasets"]
                    for c in d.get("columns", [])
                    if c.get("personal")
                }
                self.assertEqual(set(want["personal"]) - personal, set(), "not seen as personal")
                stored = got["datasets"][0]["controlTotals"]["stored"]
                self.assertEqual(want.get("stored", {}).get("rows", stored["rows"]), stored["rows"])
                if "changedLater" in want:
                    self.assertEqual(
                        got["datasets"][0]["key"]["changedLater"], want["changedLater"]
                    )
                texts = [said.getvalue()]
                for base, _, names in os.walk(folder):
                    for n in names:
                        with open(os.path.join(base, n), "rb") as f:
                            raw = f.read()
                        self.assertGreater(len(raw), 0)
                        texts += [raw.decode("utf-8", "replace"), raw.decode("cp1253", "replace")]
                self.assertGreater(len(texts), 3, "no sample was written")
                for name in want["never"]:
                    self.assertFalse(any(name in t for t in texts), f"{name} came out")


class Formats(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.csv = "id,day,amount\n" + "".join(f"{i},2026-01-{i:02d},{i}.5\n" for i in range(1, 11))

    def test_the_same_rows_in_a_csv_a_zip_a_gzip_and_json_lines(self):
        z = io.BytesIO()
        with zipfile.ZipFile(z, "w") as f:
            f.writestr("inner/a.csv", self.csv)
        lines = "\n".join(
            json.dumps({"id": i, "day": f"2026-01-{i:02d}", "amount": i + 0.5})
            for i in range(1, 11)
        )
        for name, data in (
            ("a.csv", self.csv),
            ("a.zip", z.getvalue()),
            ("a.csv.gz", gzip.compress(self.csv.encode())),
            ("a.jsonl", lines),
        ):
            with self.subTest(name):
                code, p = run(
                    self.dir.name, {name: data}, "--time", "day", "--key", "id", "--sum", "amount"
                )
                self.assertEqual(code, 0)
                stored = p["datasets"][0]["controlTotals"]["stored"]
                self.assertEqual((stored["rows"], float(stored["sums"]["amount"])), (10, 60.0))
                self.assertEqual(p["datasets"][0]["time"]["first"][:10], "2026-01-01")

    def test_the_newest_version_of_a_changed_row_counts_once(self):
        a = "id,day,amount\n1,2026-01-01,10\n2,2026-01-02,20\n"
        b = "id,day,amount\n1,2026-01-01,15\n2,2026-01-02,20\n3,2026-01-03,30\n"
        _, p = run(
            self.dir.name,
            {"x_2026-02-01.csv": a, "x_2026-02-02.csv": b},
            "--key",
            "id",
            "--sum",
            "amount",
            "--time",
            "day",
        )
        d = p["datasets"][0]
        self.assertEqual(d["controlTotals"]["read"]["rows"], 5)
        self.assertEqual(
            (
                d["controlTotals"]["stored"]["rows"],
                float(d["controlTotals"]["stored"]["sums"]["amount"]),
            ),
            (3, 65.0),
        )
        self.assertEqual((d["key"]["keys"], d["key"]["changedLater"]), (3, 1))

    def test_a_moved_or_added_column_does_not_make_a_row_look_changed(self):
        a = "id,day,amount\n1,2026-01-01,10\n2,2026-01-02,20\n"
        b = "day,id,amount,note\n2026-01-01,1,10,\n2026-01-02,2,21,\n"
        _, p = run(
            self.dir.name,
            {"x_2026-02-01.csv": a, "x_2026-02-02.csv": b},
            "--key",
            "id",
            "--time",
            "day",
        )
        self.assertEqual(p["datasets"][0]["key"]["changedLater"], 1)

    def test_a_key_that_is_not_unique_is_told(self):
        _, p = run(
            self.dir.name,
            {"a.csv": "id,day\n1,2026-01-01\n1,2026-01-02\n2,2026-01-03\n"},
            "--key",
            "id",
        )
        self.assertIn("key_not_unique", {i["code"] for i in p["datasets"][0]["issues"]})

    def test_what_cannot_be_read_is_told_and_not_skipped(self):
        code, p = run(
            self.dir.name,
            {
                "a.csv": self.csv,
                "b.pdf": b"%PDF-1.4 x",
                "c.cab": b"MSCF" + b"\0" * 40,
                "d.xml": '<!DOCTYPE a [<!ENTITY b "c">]><a><r><x>1</x></r></a>',
            },
        )
        self.assertEqual(code, 1)
        self.assertEqual(
            {
                n
                for n in ("a.csv", "b.pdf", "c.cab", "d.xml")
                if any(n in u for u in p["unreadable"])
            },
            {"b.pdf", "c.cab", "d.xml"},
        )

    def test_a_rare_value_is_counted_and_never_shown(self):
        rows = "".join(f"{i},open\n" for i in range(20)) + "20,Maria called about her son\n"
        _, p = run(self.dir.name, {"a.csv": "id,status\n" + rows})
        self.assertNotIn("Maria", json.dumps(p))


if __name__ == "__main__":
    unittest.main()
