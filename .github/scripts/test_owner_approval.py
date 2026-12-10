"""Tests for owner_approval.py. Run: python3 -m unittest discover -s .github/scripts -v"""

import json
import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from owner_approval import judge, names_sha  # noqa: E402

OWNER = "aliaksei-smaliuk"
HEAD = "3f1c9e2a7b4d5c6e8f9a0b1c2d3e4f5a6b7c8d9e"
OLD = "9a8b7c6d5e4f3a2b1c0d9e8f7a6b5c4d3e2f1a0b"
SCRIPT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "owner_approval.py")


def c(body, user=OWNER, editor=None, editors=(), via_app=None):
    return {"user": user, "via_app": via_app, "editor": editor, "editors": list(editors), "body": body}


class Judge(unittest.TestCase):
    def approved(self, comments, head=HEAD):
        return judge(comments, head, OWNER)[0]

    def test_full_sha_by_owner_approves(self):
        self.assertTrue(self.approved([c(f"Looked at it: {HEAD}")]))

    def test_short_sha_by_owner_approves(self):
        self.assertTrue(self.approved([c(f"lgtm {HEAD[:12]}")]))
        self.assertTrue(self.approved([c(f"{HEAD[:12]}.")]))

    def test_uppercase_sha_approves(self):
        self.assertTrue(self.approved([c(HEAD.upper())]))

    def test_no_comments_blocks(self):
        ok, description = judge([], HEAD, OWNER)
        self.assertFalse(ok)
        self.assertIn(HEAD[:12], description)

    def test_comment_without_sha_blocks(self):
        self.assertFalse(self.approved([c("LGTM, ship it")]))

    def test_older_sha_blocks(self):
        # Approval of a previous commit: a new push needs a new comment.
        self.assertFalse(self.approved([c(f"approved {OLD}"), c(f"approved {OLD[:12]}")]))

    def test_sha_from_someone_else_blocks(self):
        self.assertFalse(self.approved([c(HEAD, user="someone-else"), c(HEAD, user="github-actions[bot]")]))

    def test_login_lookalikes_block(self):
        self.assertFalse(self.approved([c(HEAD, user=OWNER + "-bot"), c(HEAD, user="x" + OWNER), c(HEAD, user=None)]))

    def test_git_short_sha_of_7_blocks(self):
        # 7 hex digits can be matched by a crafted commit in minutes; the gate wants 12.
        self.assertFalse(self.approved([c(HEAD[:7]), c(HEAD[:10])]))

    def test_prefix_shorter_than_12_blocks(self):
        self.assertFalse(self.approved([c(HEAD[:11])]))

    def test_non_prefix_substring_blocks(self):
        self.assertFalse(self.approved([c(HEAD[1:12]), c(HEAD[5:40])]))

    def test_sha_glued_to_other_text_blocks(self):
        self.assertFalse(self.approved([c("x" + HEAD), c(HEAD + "z"), c("_" + HEAD[:12])]))

    def test_longer_hex_run_blocks(self):
        # 41+ hex digits is not the sha.
        self.assertFalse(self.approved([c(HEAD + "0")]))

    def test_deleted_comment_no_longer_approves(self):
        # The workflow re-reads comments live; a deleted comment is simply absent.
        self.assertTrue(self.approved([c(HEAD)]))
        self.assertFalse(self.approved([]))

    def test_edited_comment_counts_by_current_body(self):
        self.assertFalse(self.approved([c("will check later")]))
        self.assertTrue(self.approved([c(f"checked {HEAD[:13]}")]))

    def test_one_matching_comment_among_others_approves(self):
        self.assertTrue(self.approved([c("first look"), c(HEAD, user="someone-else"), c(f"ok {HEAD[:14]}")]))

    def test_owner_comment_edited_by_owner_approves(self):
        self.assertTrue(self.approved([c(HEAD, editor=OWNER, editors=[OWNER, OWNER])]))

    def test_owner_comment_edited_by_someone_else_blocks(self):
        # Anyone with write access, or a PR workflow's token, can edit the owner's comment to name a new head.
        self.assertFalse(self.approved([c(HEAD, editor="someone-else", editors=[OWNER, "someone-else"])]))
        self.assertFalse(self.approved([c(HEAD, editor="github-actions[bot]", editors=[OWNER, "github-actions[bot]"])]))

    def test_someone_else_anywhere_in_edit_history_blocks(self):
        # The owner editing last does not clear an earlier foreign edit.
        self.assertFalse(self.approved([c(HEAD, editor=OWNER, editors=[OWNER, "someone-else", OWNER])]))

    def test_deleted_account_in_edit_history_blocks(self):
        self.assertFalse(self.approved([c(HEAD, editor=None, editors=[None])]))
        self.assertFalse(self.approved([c(HEAD, editor=OWNER, editors=[None])]))

    def test_comment_without_edit_fields_is_bad_input(self):
        for bad in [{"user": OWNER, "via_app": None, "body": HEAD},
                    {"user": OWNER, "via_app": None, "editor": None, "body": HEAD},
                    {"user": OWNER, "via_app": None, "editor": None, "editors": None, "body": HEAD}]:
            with self.assertRaises(ValueError):
                judge([bad], HEAD, OWNER)

    def test_comment_posted_through_an_app_blocks(self):
        # An app holding the owner's user token can comment as the owner; that is not the owner looking.
        self.assertFalse(self.approved([c(HEAD, via_app="some-app")]))

    def test_comment_without_via_app_is_bad_input(self):
        with self.assertRaises(ValueError):
            judge([{"user": OWNER, "editor": None, "editors": [], "body": HEAD}], HEAD, OWNER)

    def test_non_object_comment_is_bad_input(self):
        for bad in [[HEAD], None, 42]:
            with self.assertRaises(ValueError):
                judge([bad], HEAD, OWNER)

    def test_sha_glued_to_non_ascii_letter_blocks(self):
        self.assertFalse(self.approved([c("\u00e9" + HEAD[:12]), c(HEAD[:12] + "\u0436")]))

    def test_sha_in_markup_approves(self):
        for body in [f"`{HEAD[:12]}`", f"**{HEAD}**", f"https://github.com/o/r/commit/{HEAD}", f"sha:{HEAD[:13]}"]:
            self.assertTrue(self.approved([c(body)]), body)

    def test_bad_head_sha_raises(self):
        for bad in ["", HEAD[:39], HEAD + "a", "g" * 40]:
            with self.assertRaises(ValueError):
                judge([], bad, OWNER)

    def test_empty_owner_raises(self):
        with self.assertRaises(ValueError):
            judge([c(HEAD, user="")], HEAD, "")

    def test_names_sha_multiple_tokens(self):
        self.assertTrue(names_sha(f"{OLD[:12]} then {HEAD[:12]}", HEAD))


class Cli(unittest.TestCase):
    def run_cli(self, comments, head=HEAD, owner=OWNER, raw=None):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "comments.jsonl")
            with open(path, "w", encoding="utf-8") as f:
                f.write(raw if raw is not None else "".join(json.dumps(x) + "\n" for x in comments))
            return subprocess.run([sys.executable, SCRIPT, path, head, owner], capture_output=True, text=True)

    def test_exit_codes(self):
        self.assertEqual(self.run_cli([c(HEAD)]).returncode, 0)
        self.assertEqual(self.run_cli([c(OLD)]).returncode, 1)
        self.assertEqual(self.run_cli([], head="nope").returncode, 2)
        self.assertEqual(self.run_cli(None, raw="{not json\n").returncode, 2)
        self.assertEqual(self.run_cli(None, raw="[1, 2]\n").returncode, 2)

    def test_odd_bodies_survive_jsonl(self):
        r = self.run_cli([c(f"line1\nline2 \"quoted\" {HEAD[:12]}\n☃")])
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("approved", r.stdout)


class JoinComments(unittest.TestCase):
    """join_comments.jq, which the workflow runs to add via_app (REST) to the GraphQL comments."""

    JQ = os.path.join(os.path.dirname(os.path.abspath(__file__)), "join_comments.jq")

    def join(self, gql, rest):
        with tempfile.TemporaryDirectory() as d:
            g, r = os.path.join(d, "gql.jsonl"), os.path.join(d, "rest.jsonl")
            for path, rows in ((g, gql), (r, rest)):
                with open(path, "w", encoding="utf-8") as f:
                    f.write("".join(json.dumps(x) + "\n" for x in rows))
            out = subprocess.run(["jq", "-c", "--slurpfile", "rest", r, "-f", self.JQ, g],
                                 capture_output=True, text=True, check=True).stdout
            return [json.loads(line) for line in out.splitlines()]

    def gql(self, id, body=HEAD):
        return {"id": id, "user": OWNER, "editor": None, "editors": [], "body": body}

    def test_matching_ids_get_their_app(self):
        rows = self.join([self.gql(1), self.gql(2)], [{"id": 2, "via_app": "some-app"}, {"id": 1, "via_app": None}])
        self.assertEqual([r["via_app"] for r in rows], [None, "some-app"])
        self.assertTrue(all("id" not in r for r in rows))
        self.assertTrue(judge(rows[:1], HEAD, OWNER)[0])
        self.assertFalse(judge(rows[1:], HEAD, OWNER)[0])

    def test_missing_or_duplicate_rest_row_is_unknown_and_blocks(self):
        rows = self.join([self.gql(1), self.gql(2)], [{"id": 2, "via_app": None}, {"id": 2, "via_app": None}])
        self.assertEqual([r["via_app"] for r in rows], ["unknown", "unknown"])
        self.assertFalse(judge(rows, HEAD, OWNER)[0])

    def test_odd_bodies_survive(self):
        body = f"line1\n\"q\" \\ {HEAD[:12]} \u2603"
        rows = self.join([self.gql(7, body)], [{"id": 7, "via_app": None}])
        self.assertEqual(rows[0]["body"], body)
        self.assertTrue(judge(rows, HEAD, OWNER)[0])


if __name__ == "__main__":
    unittest.main()
