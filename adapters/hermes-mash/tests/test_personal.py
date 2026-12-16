from datetime import datetime, timezone
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from hermes_mash.personal import PersonalState, personal_input, named_gateway
from hermes_mash.patrol import save_diary
from hermes_mash.settings import data_root
from hermes_mash.state import Fault


class PersonalDesktopTests(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        staged = self.root / "runtime" / "staged"
        staged.mkdir(parents=True)
        self.pdf = staged / "selected.pdf"
        self.pdf.write_bytes(b"%PDF-1.4 synthetic")
        self.item = {"kind": "file", "mime": "application/pdf", "localPath": str(self.pdf)}
        self.payload = {"roleId": "official.mash.paladin", "letterId": "one",
                        "clientMessageId": "msg_1", "attachments": [self.item], "text": "read"}

    def test_continuation_survives_staging_cleanup_and_stays_in_one_letter(self):
        first = personal_input(self.payload, {}, self.root)
        self.pdf.unlink()
        letter = {"turns": [{"turnId": "msg_1", "role": "user", "attachments": [{"kind": "file"}]}]}
        second = dict(self.payload, attachments=[], clientMessageId="msg_2", text="page 6")
        resume = personal_input(second, letter, self.root)
        saved, = list((self.root / "hermes-inbox").rglob("*.pdf"))
        self.assertEqual(saved.read_bytes(), b"%PDF-1.4 synthetic")
        for message in (first, resume):
            self.assertIn(saved.as_posix(), message)
            self.assertNotIn(self.pdf.as_posix(), message)
        self.assertEqual(personal_input(dict(second, letterId="other"), letter, self.root), "page 6")
        self.assertEqual(personal_input(dict(second, roleId="other"), letter, self.root), "page 6")
        saved.write_bytes(b"%PDF-forged")
        self.assertNotIn(saved.as_posix(), personal_input(second, letter, self.root))

    def test_shared_archive_and_delete_cleanup(self):
        state = PersonalState(self.root / "mash-data")
        req = dict(self.payload, mainChannelId="main")
        role = req["roleId"]
        state.bootstrap(role, "main", "one")
        personal_input(req, {}, self.root)
        state.record_turn(req, "msg_1", "question", "answer", [], "session1",
                          attachments=[{"kind": "file", "title": "synthetic"}])
        reopened = PersonalState(self.root / "mash-data")
        letter = reopened.active(role, "main", "one")
        self.assertEqual(letter["sessionId"], "session1")
        self.assertNotIn(self.root.as_posix(), str(letter))
        self.assertIn("hermes-inbox", personal_input(dict(req, attachments=[]), letter, self.root))
        # Without a generator this coroutine does local file work only.
        now = datetime.now(timezone.utc)
        facts = {"todayMinutes": 0, "completedToday": []}
        for expected in (True, False):
            with self.assertRaises(StopIteration) as done:
                save_diary(reopened, role, now, facts).send(None)
            self.assertEqual(done.exception.value, expected)
        self.assertEqual(len(state.entries(role)), 1)
        state.letter("letter.history.delete", req, "receipt-1")
        self.assertFalse(list((self.root / "hermes-inbox").rglob("*.pdf")))
        self.assertTrue(self.pdf.exists())

    def test_invalid_or_unstaged_original_is_denied(self):
        for source in [self.root / "outside.pdf", self.pdf]:
            source.write_bytes(b"%PDF-1.4" if source != self.pdf else b"bad")
            self.item["localPath"] = str(source)
            with self.assertRaises(Fault):
                personal_input(self.payload, {}, self.root)

    def test_dedicated_agent_only(self):
        profile = self.root / "profiles" / "mash"
        profile.mkdir(parents=True)
        with self.assertRaises(Fault):
            named_gateway(None, self.root)
        (profile / ".env").write_text("API_SERVER_KEY=" + "a" * 64 + "\n")
        self.assertEqual(named_gateway(None, self.root).base, "http://127.0.0.1:8642/p/mash")

    def test_desktop_state_does_not_touch_native_profile(self):
        with patch.dict(os.environ, {"MASH_DESKTOP_STATE": str(self.root)}):
            self.assertEqual(data_root(), self.root / "mash-data")
        with patch.dict(os.environ, {"MASH_DESKTOP_STATE": "../bad"}):
            with self.assertRaises(Fault):
                data_root()


if __name__ == "__main__":
    unittest.main()
