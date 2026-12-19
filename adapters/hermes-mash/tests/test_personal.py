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

    def test_ordered_shared_documents_and_atomic_rejection(self):
        other = self.pdf.with_name("other.pdf")
        other.write_bytes(b"%PDF-other")
        pair = [self.item, dict(self.item, localPath=str(other))]
        first = personal_input(dict(self.payload, attachments=pair), {}, self.root)
        second = personal_input(dict(self.payload, attachments=pair, clientMessageId="again"), {}, self.root)
        self.assertEqual(first, second)
        saved = list((self.root / "hermes-inbox").rglob("*.pdf"))
        self.assertEqual(len(saved), 2)
        self.assertTrue(all(p.as_posix() in first for p in saved))
        other.write_bytes(b"bad")
        self.pdf.write_bytes(b"%PDF-new")
        with self.assertRaises(Fault):
            personal_input(dict(self.payload, attachments=pair, clientMessageId="invalid"), {}, self.root)
        self.assertEqual(len(list((self.root / "hermes-inbox").rglob("*.pdf"))), 2)

    def test_resolve_only_committed_reference_and_full_text(self):
        state = PersonalState(self.root / "mash-data")
        state.bootstrap(self.payload["roleId"], "main", "one")
        path = self.pdf.with_suffix(".md")
        path.write_bytes(b"A" * 13000)
        item = dict(self.item, id="a1", mime="text/plain", fileType="md", localPath=str(path))
        req = dict(self.payload, attachments=[item], turnId="msg_1", attachmentId="a1")
        personal_input(req, {}, self.root)
        with self.assertRaises(Fault):
            state.letter("letter.attachment.resolve", req)
        state.record_turn(req, "msg_1", "", "MEDIA: secret", [], "session",
                          attachments=[dict(id="a1", kind="file", managed=True, offset=0)])
        ref = state.letter("letter.attachment.resolve", req)
        saved = self.root / "hermes-inbox" / ref["scope"] / ref["object"]
        self.assertEqual(saved.read_bytes(), path.read_bytes())
        for changes in [dict(turnId="other"), dict(letterId="other"), dict(attachmentId="fake")]:
            with self.assertRaises(Fault):
                state.letter("letter.attachment.resolve", dict(req, **changes))
        saved.write_bytes(b"forged")
        with self.assertRaises(Fault):
            state.letter("letter.attachment.resolve", req)

    def test_explicit_followup_and_abandoned_message_cleanup(self):
        from hermes_mash.personal import reconcile
        state = PersonalState(self.root / "mash-data")
        state.bootstrap(self.payload["roleId"], "main", "one")
        first = dict(self.payload, attachments=[dict(self.item, id="first")])
        personal_input(first, {}, self.root)
        state.record_turn(first, "msg_1", "", "ok", [], "session",
                          attachments=[dict(id="first", kind="file", managed=True, offset=0)])
        personal_input(dict(first, clientMessageId="shared"), {}, self.root)
        self.pdf.write_bytes(b"%PDF-other")
        personal_input(dict(first, clientMessageId="abandoned"), {}, self.root)
        letter = state.letter("letter.history.get", first)
        reconcile(self.root, first, letter)
        saved, = list((self.root / "hermes-inbox").rglob("*.pdf"))
        self.assertEqual(saved.read_bytes(), b"%PDF-1.4 synthetic")
        followup = dict(first, attachments=[], followupTurn="msg_1", followupId="first")
        self.assertIn(saved.as_posix(), personal_input(followup, letter, self.root))
        with self.assertRaises(Fault):
            personal_input(dict(followup, followupId="unknown"), letter, self.root)

    def test_restart_retries_orphan_without_collecting_committed_objects(self):
        from hermes_mash.personal import PersonalAdapter, manifest, scope
        from types import SimpleNamespace
        state = PersonalState(self.root / "mash-data")
        role = self.payload["roleId"]
        state.bootstrap(role, "main", "one")
        req = dict(self.payload, attachments=[dict(self.item, id="first")])
        personal_input(req, {}, self.root)
        state.record_turn(req, "msg_1", "", "ok", [],
                          attachments=[dict(id="first", kind="file", managed=True, offset=0)])
        folder = scope(self.root, role, "one")
        original = next(folder.glob("*.pdf"))
        retry = dict(req, clientMessageId="msg_2")
        self.pdf.write_bytes(b"%PDF-incomplete")
        personal_input(retry, {}, self.root)
        self.assertEqual(len(list(folder.glob("*.pdf"))), 2)
        self.pdf.write_bytes(b"%PDF-retry")
        letter = PersonalState(self.root / "mash-data").active(role, "main", "one")
        PersonalAdapter.prepare_input(SimpleNamespace(root=self.root), retry, letter)
        self.assertEqual({p.read_bytes() for p in folder.glob("*.pdf")}, {b"%PDF-retry", b"%PDF-1.4 synthetic"})
        manifest(folder, "msg_1").unlink()
        PersonalAdapter.prepare_input(SimpleNamespace(root=self.root), dict(req, attachments=[]), letter)
        self.assertTrue(original.exists())
        self.assertTrue(self.pdf.is_file())

    def test_reject_unapproved_staged_text_extension(self):
        for suffix in ("exe", "js", "py", "zip"):
            item = dict(self.item, id="file", mime="text/plain", fileType=suffix)
            with self.assertRaises(Fault):
                personal_input(dict(self.payload, attachments=[item]), {}, self.root)

    def test_source_is_inert_text_and_order_survives_replay(self):
        from hermes_mash.delivery import Delivery, register
        from hermes_mash.personal import scope
        run = dict(id="run_" + "d"*32, native="native", role=self.payload["roleId"], letter="one")
        state = PersonalState(self.root / "mash-data")
        state.bootstrap(run["role"], "main", "one")
        with Delivery(self.root, run, self.payload) as delivery:
            for name, content in [("fake.exe", "data"), ("../bad.py", "x"), ("a.js", "token=secret"),
                                  ("binary.cs", "a\x00b"), ("CON.js", "text")]:
                with self.assertRaises(Fault):
                    register(self.root, run["id"], name, content)
            marks = []
            for name, content in [("report.md", "# Report"), ("render.js", "const sample = 42;"),
                                  ("data.csv", 'x,y\n1,"line\nbreak"')]:
                proof = register(self.root, run["id"], name, content)
                delivery.observe("tool.completed", dict(run_id="native", tool="mcp__mash_desk_kit__deliver_file",
                                                       tool_call_id=name, error=False, preview=proof))
                marks.append(proof)
            text, files = delivery.finish("前😀" + marks[0] + "后" + marks[1] + marks[2], "reply")
        for _ in range(2):
            state.record_turn(self.payload, "msg_1", "read", text, [], reply_id="reply", reply_attachments=files)
        fresh = PersonalState(self.root / "mash-data")
        turns = fresh.letter("letter.history.get", self.payload)["turns"]
        self.assertEqual(len(turns), 2)
        self.assertEqual([b["type"] for b in turns[-1]["blocks"]], ["text","file","text","file","file"])
        self.assertEqual([a["offset"] for a in turns[-1]["attachments"]], [3, 4, 4])
        source = turns[-1]["attachments"][1]
        self.assertEqual(source["title"], "render.js")
        ref = fresh.letter("letter.attachment.resolve", dict(self.payload, turnId="reply", attachmentId=source["id"]))
        path = scope(self.root, run["role"], "one") / ref["object"]
        self.assertEqual(path.suffix, ".txt")
        self.assertEqual(path.read_bytes(), b"const sample = 42;")
        self.assertEqual(list(path.parent.glob("*.js")), [])

    def test_binary_delivery_snapshot_and_order(self):
        from PIL import Image
        from hermes_mash.delivery import Delivery, register
        from hermes_mash.personal import scope
        run = dict(id="run_" + "a"*32, native="native", role=self.payload["roleId"], letter="one")
        with Delivery(self.root, run, self.payload) as delivery:
            marks, originals = [], []
            for name in ("sample.pdf", "sample.png"):
                path = delivery.outbox / name
                Image.new("RGB", (40, 20), "blue").save(path)
                originals.append(path.read_bytes())
                event = dict(run_id="native", tool="mcp__mash_desk_kit__deliver_file",
                             tool_call_id=name, error=False, preview="")
                delivery.observe("tool.started", event)
                marks.append(register(self.root, run["id"], name))
                path.write_bytes(b"replaced")
                delivery.observe("tool.completed", event)
            text, files = delivery.finish("😀" + "中".join(reversed(marks)), "reply")
            self.assertEqual(text, "😀中")
            self.assertEqual([(x["kind"], x["offset"]) for x in files], [("polaroid", 2), ("file", 3)])
            folder = scope(self.root, run["role"], "one")
            for ext, raw in zip(("pdf", "png"), originals):
                self.assertEqual(next(folder.glob("*." + ext)).read_bytes(), raw)
        self.assertFalse(delivery.folder.exists())
        self.assertFalse(delivery.outbox.exists())

    def test_binary_delivery_rejects_unsafe_sources(self):
        from hermes_mash.delivery import Delivery, register
        run = dict(id="run_" + "b"*32, role=self.payload["roleId"], letter="one")
        with Delivery(self.root, run, self.payload) as delivery:
            folder = delivery.outbox
            (folder / "bad.pdf").write_bytes(b"%PDF-1.4 fake\n%%EOF")
            (folder / "bad.png").write_bytes(b"\x89PNG\r\n\x1a\ninvalid")
            (folder / "huge.png").write_bytes(bytes(4194305))
            os.link(self.pdf, folder / "linked.pdf")
            for name in ("bad.pdf", "bad.png", "huge.png", "linked.pdf", "../selected.pdf",
                         "NUL.png", "C:/file.png", "missing.png", "x.pdf:ads.png"):
                with self.subTest(name=name), self.assertRaises(Fault):
                    register(self.root, run["id"], name)
            with self.assertRaises(Fault):
                register(self.root, run["id"], "bad.png", "base64")
            self.assertFalse(list(delivery.registrations()))
        self.assertTrue(self.pdf.exists())

    def test_binary_delivery_rejects_replaced_outbox(self):
        from PIL import Image
        from hermes_mash.delivery import Delivery, register
        run = dict(id="run_" + "c"*32, role=self.payload["roleId"], letter="one")
        with Delivery(self.root, run, self.payload) as delivery:
            original = delivery.outbox.rename(delivery.folder / "original")
            delivery.outbox.mkdir()
            try:
                Image.new("RGB", (8, 8)).save(delivery.outbox / "other.png")
                with self.assertRaises(Fault):
                    register(self.root, run["id"], "other.png")
            finally:
                (delivery.outbox / "other.png").unlink()
                delivery.outbox.rmdir()
                original.rename(delivery.outbox)

    def test_dynamic_delivery_scope_rejects_mismatch_and_swapped_lease(self):
        from hermes_mash.delivery import Delivery, register
        first = dict(id="run_" + "1"*32, role=self.payload["roleId"], letter="one")
        second = dict(id="run_" + "2"*32, role="fixture.other", letter="one")
        for invalid in [dict(first, role="fixture.other"), dict(first, letter="other")]:
            with self.assertRaises(Fault):
                Delivery(self.root, invalid, self.payload)
        other = dict(self.payload, roleId=second["role"])
        with Delivery(self.root, first, self.payload) as a, Delivery(self.root, second, other) as b:
            register(self.root, first["id"], "sample.txt", "one")
            register(self.root, second["id"], "sample.txt", "two")
            self.assertEqual(list(dict(a.registrations()).values()), [("sample.txt", b"one")])
            self.assertEqual(list(dict(b.registrations()).values()), [("sample.txt", b"two")])
            (a.folder / "active").write_bytes((b.folder / "active").read_bytes())
            with self.assertRaises(Fault):
                register(self.root, first["id"], "sample.txt", "bad")

    def test_deliver_requires_matching_tool_receipt_and_active_run(self):
        from hermes_mash.delivery import Delivery, register
        run = {"id": "run_" + "a"*32, "native": "gateway-one", "role": self.payload["roleId"], "letter": "one"}
        payload = dict(self.payload, acceptDeliveries=True)
        with Delivery(self.root, run, payload) as delivery:
            with self.assertRaises(Fault):
                register(self.root, run["id"], "../secret.txt", "x")
            proof = register(self.root, run["id"], "report.md", "synthetic")
            forged = dict(run_id="gateway-two", tool="mcp_mash_desk_kit_deliver_file",
                          tool_call_id="tool1", error=False, preview=proof)
            delivery.observe("tool.completed", forged)
            self.assertFalse(delivery.accepted)
            delivery.observe("tool.completed", dict(forged, run_id=run["native"], tool="terminal"))
            self.assertFalse(delivery.accepted)
            delivery.observe("tool.completed", dict(forged, run_id=run["native"]))
            delivery.observe("tool.completed", dict(forged, run_id=run["native"]))
            text, files = delivery.finish("前" + proof + "后", "reply")
            self.assertEqual(text, "前后")
            self.assertEqual(len(files), 1)
            self.assertEqual(files[0]["offset"], 1)
            self.assertEqual(files[0]["title"], "report.md")
        with self.assertRaises(Fault):
            register(self.root, run["id"], "other.txt", "x")

    def test_empty_preview_needs_paired_events_registration_and_exact_final_marker(self):
        from hermes_mash.delivery import Delivery, register
        run = dict(id="run_" + "b"*32, native="gateway-one", role=self.payload["roleId"], letter="one")
        event = dict(run_id=run["native"], tool="mcp__mash_desk_kit__deliver_file",
                     tool_call_id="tool1", error=False, preview="")
        with Delivery(self.root, run, self.payload) as delivery:
            delivery.observe("tool.started", event)
            marker = register(self.root, run["id"], "report.md", "sample")
            for changes in (dict(run_id="other"), dict(tool_call_id="other"), dict(tool="terminal")):
                delivery.observe("tool.completed", dict(event, **changes))
                self.assertEqual(delivery.finish(marker, "reply"), (marker, []))
            delivery.observe("tool.completed", event)
            forged = "[[file:" + "0"*32 + "]]"
            self.assertEqual(delivery.finish(forged, "reply"), (forged, []))
            late = register(self.root, run["id"], "late.txt", "late")
            delivery.observe("tool.completed", event)
            self.assertEqual(delivery.finish(late, "reply"), (late, []))
            text, files = delivery.finish("甲" + marker + "乙", "reply")
            self.assertEqual(text, "甲乙")
            self.assertEqual([item["title"] for item in files], ["report.md"])

    def test_empty_preview_rejects_failed_or_ambiguous_delivery(self):
        from hermes_mash.delivery import Delivery, register
        for failed, count in [(True, 1), (False, 2)]:
            run = dict(id="run_" + "c"*32, native="gateway-one", role=self.payload["roleId"], letter="one")
            event = dict(run_id=run["native"], tool="mcp__mash_desk_kit__deliver_file",
                         tool_call_id="tool1", error=failed, preview="")
            with Delivery(self.root, run, self.payload) as delivery:
                delivery.observe("tool.started", event)
                proofs = [register(self.root, run["id"], "sample.txt", "demo")
                          for _ in range(count)]
                delivery.observe("tool.completed", event)
                for proof in proofs:
                    self.assertEqual(delivery.finish(proof, "reply"), (proof, []))

    def test_managed_image_is_the_same_bytes_sent_with_document(self):
        import base64
        image = self.pdf.with_suffix(".png")
        image.write_bytes(base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="))
        photo = dict(id="image", kind="image", offset=0, mime="image/png", localPath=str(image))
        document = dict(self.item, id="pdf", offset=0)
        result = personal_input(dict(self.payload, attachments=[photo, document]), {}, self.root)
        saved, = (self.root / "hermes-inbox").rglob("*.png")
        parts = result[0]["content"]
        self.assertEqual(saved.read_bytes(), base64.b64decode(parts[1]["image_url"]["url"].split(",")[1]))
        self.assertNotIn(saved.as_posix(), parts[0]["text"])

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
        for expected in (False, False):
            with self.assertRaises(StopIteration) as done:
                save_diary(reopened, role, now, facts).send(None)
            self.assertEqual(done.exception.value, expected)
        self.assertEqual(state.entries(role), [])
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
