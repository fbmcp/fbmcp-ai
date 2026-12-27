"""python3 -m unittest discover tests"""

import contextlib
import copy
import io
import os
import re
import tempfile
import unittest

import clients  # first: it adds the folder of the scripts to the path

# isort: split
import check


class Stages(unittest.TestCase):
    """Each sector from its messy export to an accepted setup."""

    def test_each_sector_goes_through_the_three_stages(self):
        import compare_totals

        for sector in clients.SECTORS:
            with (
                self.subTest(sector),
                tempfile.TemporaryDirectory() as d,
                contextlib.redirect_stdout(io.StringIO()) as said,
            ):
                x, _, s = clients.client(sector, d)
                self.assertEqual(check.main(["ready", "pains", d]), 0, said.getvalue())
                self.assertEqual(check.main(["ready", "setup", d]), 0, said.getvalue())
                self.assertIn("yes", {f["answer"] for f in x["fit"]})
                clients.save(d, "portal.json", clients.portal_answer(x))
                self.assertEqual(
                    compare_totals.main([d, os.path.join(d, "portal.json")]), 0, said.getvalue()
                )
                s = check.load(os.path.join(d, "setup.json"))
                s["accepted"] = {"by": "the manager", "date": "2026-12-20"}
                clients.save(d, "setup.json", s)
                self.assertEqual(check.main(["folder", d]), 0, said.getvalue())


class Rules(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with tempfile.TemporaryDirectory() as d, contextlib.redirect_stdout(io.StringIO()):
            cls.files = clients.client("hotels", d)

    def errors(self, change=None, accepted=False):
        x, p, s = copy.deepcopy(self.files)
        if accepted:
            s["accepted"] = {"by": "the manager", "date": "2026-12-20"}
        if change:
            change(x, p, s)
        with tempfile.TemporaryDirectory() as d:
            for name, value in (("xray.json", x), ("pains.json", p), ("setup.json", s)):
                clients.save(d, name, value)
            return "\n".join(check.check_folder(d)[0])

    def test_the_sample_client_is_right(self):
        self.assertEqual(self.errors(), "")

    def test_an_answer_needs_a_field_that_is_there(self):
        self.assertIn(
            "has no field lead_time",
            self.errors(lambda x, p, s: p["pains"][0]["answers"][0].update(fields=["lead_time"])),
        )

    def test_an_answer_may_not_show_a_personal_field(self):
        self.assertIn(
            "is personal",
            self.errors(lambda x, p, s: p["pains"][0]["answers"][0].update(fields=["guest_name"])),
        )

    def test_a_problem_that_is_not_solved_says_what_is_missing(self):
        self.assertIn(
            "say what is missing", self.errors(lambda x, p, s: p["pains"][1].pop("missing"))
        )

    def test_a_yearly_amount_says_where_it_comes_from(self):
        self.assertIn(
            "needs currency, from and how",
            self.errors(lambda x, p, s: p["pains"][0]["cost"].pop("how")),
        )

    def test_a_forgotten_infrastructure_question(self):
        self.assertIn(
            "infrastructure: backups is missing",
            self.errors(
                lambda x, p, s: x.update(
                    infrastructure=[i for i in x["infrastructure"] if i["item"] != "backups"]
                )
            ),
        )

    def test_a_fit_table_from_before_a_change(self):
        self.assertIn(
            "run check.py fit again",
            self.errors(lambda x, p, s: x["datasets"][0].update(derived=[])),
        )

    def test_personal_data_in_a_client_file(self):
        self.assertIn(
            "e-mail address",
            self.errors(lambda x, p, s: x["open"].append("ask maria@hotel.example")),
        )
        self.assertIn(
            "card number", self.errors(lambda x, p, s: x["open"].append("card 4111 1111 1111 1111"))
        )

    def test_sums_are_not_taken_for_card_numbers(self):
        self.assertEqual(check.leaks({"sum": "4111111111111111.25"}), [])

    def test_setup_is_not_accepted_while_something_is_open(self):
        found = self.errors(accepted=True)
        self.assertIn("main-data was never compared", found)

        def wrong(x, p, s):
            s["totals"] = [
                {
                    "dataset": "main-data",
                    "workflow": "main-flow",
                    "what": "rows",
                    "expected": "60",
                    "found": "59",
                    "match": False,
                }
            ]
            s["pains"] = []

        found = self.errors(wrong, accepted=True)
        self.assertIn("not explained", found)
        self.assertIn("late was promised but not shown", found)

    def test_setup_waits_for_the_approved_report(self):
        x, p, _ = copy.deepcopy(self.files)
        p["report"]["approved"] = None
        with tempfile.TemporaryDirectory() as d, contextlib.redirect_stdout(io.StringIO()) as said:
            clients.save(d, "xray.json", x)
            clients.save(d, "pains.json", p)
            self.assertEqual(check.main(["ready", "setup", d]), 1)
            self.assertIn("has not approved", said.getvalue())


class Skills(unittest.TestCase):
    """The skills agree with the scripts and with each other."""

    def folder(self, kind, sector):
        return os.path.join(clients.ROOT, "skills", f"{kind}-{sector}")

    def test_every_sector_has_its_three_skills_and_their_files(self):
        want = {
            "xray": ["fit.json"],
            "pains": ["questions.md", "answers.md"],
            "setup": ["workflows.md"],
        }
        for sector in clients.SECTORS:
            for kind, files in want.items():
                with self.subTest(f"{kind}-{sector}"):
                    with open(
                        os.path.join(self.folder(kind, sector), "SKILL.md"), encoding="utf-8"
                    ) as f:
                        text = f.read()
                    self.assertIn(f"\nname: {kind}-{sector}\n", text)
                    self.assertLessEqual(len(re.search(r"\ndescription: (.*)\n", text)[1]), 1024)
                    self.assertEqual(
                        [
                            n
                            for n in files
                            if not os.path.exists(os.path.join(self.folder(kind, sector), n))
                        ],
                        [],
                    )

    def test_the_figures_use_roles_and_fields_the_xray_page_names(self):
        for sector in clients.SECTORS:
            table = check.load(os.path.join(self.folder("xray", sector), "fit.json"))
            with open(os.path.join(self.folder("xray", sector), "SKILL.md"), encoding="utf-8") as f:
                page = f.read()
            for figure in table["figures"]:
                with self.subTest(f"{sector}: {figure['figure']}"):
                    self.assertEqual(set(figure["roles"]) - set(table["roles"]), set())
                    names = {n for wanted in figure["anyOf"] for n in wanted} - {"@time"}
                    self.assertEqual(
                        {n for n in names if f"`{n}`" not in page}, set(), "not named in SKILL.md"
                    )

    def test_answers_name_fields_the_xray_page_names(self):
        for sector in clients.SECTORS:
            with open(os.path.join(self.folder("xray", sector), "SKILL.md"), encoding="utf-8") as f:
                page = f.read()
            with open(
                os.path.join(self.folder("pains", sector), "answers.md"), encoding="utf-8"
            ) as f:
                rows = [line.split("|") for line in f if line.startswith("|")][2:]
            for row in rows:
                with self.subTest(f"{sector}:{row[1]}"):
                    fields = set(re.findall(r"`([a-z_]+)`", row[3])) - {"exp_"}
                    self.assertEqual(
                        {n for n in fields if f"`{n}`" not in page},
                        set(),
                        "not named in the X-Ray's SKILL.md",
                    )


if __name__ == "__main__":
    unittest.main()
