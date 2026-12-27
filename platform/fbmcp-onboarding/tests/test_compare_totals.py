"""python3 -m unittest discover tests"""

import contextlib
import io
import os
import tempfile
import unittest

import clients  # first: it adds the folder of the scripts to the path

# isort: split
import check
import compare_totals


class Totals(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        with contextlib.redirect_stdout(io.StringIO()):
            self.xray = clients.client("hotels", self.dir.name)[0]

    def run_with(self, **changes):
        answer = clients.portal_answer(self.xray)
        answer["main-flow"].update(changes)
        clients.save(self.dir.name, "portal.json", answer)
        with contextlib.redirect_stdout(io.StringIO()):
            code = compare_totals.main([self.dir.name, os.path.join(self.dir.name, "portal.json")])
        return code, {
            t["what"]: t for t in check.load(os.path.join(self.dir.name, "setup.json"))["totals"]
        }

    def test_equal(self):
        code, totals = self.run_with()
        self.assertEqual(code, 0)
        self.assertEqual(set(totals), {"rows", "sum of room_revenue", "first day", "last day"})

    def test_one_row_less_is_a_difference(self):
        code, totals = self.run_with(rows=59)
        self.assertEqual((code, totals["rows"]["match"]), (1, False))

    def test_a_sum_may_differ_by_rounding_only(self):
        right = float(self.xray["datasets"][0]["controlTotals"]["sums"]["room_revenue"])
        self.assertEqual(self.run_with(sums={"room_revenue": right + 0.009})[0], 0)
        self.assertEqual(self.run_with(sums={"room_revenue": right + 1})[0], 1)

    def test_a_missing_sum_is_a_difference(self):
        self.assertEqual(self.run_with(sums={})[0], 1)

    def test_an_explanation_holds_only_for_the_same_numbers(self):
        self.run_with(rows=59)
        path = os.path.join(self.dir.name, "setup.json")
        setup = check.load(path)
        next(t for t in setup["totals"] if t["what"] == "rows")["explanation"] = (
            "one test booking left out; the manager agreed"
        )
        clients.save(self.dir.name, "setup.json", setup)
        self.assertEqual(self.run_with(rows=59)[0], 0)
        self.assertEqual(self.run_with(rows=58)[0], 1)


if __name__ == "__main__":
    unittest.main()
