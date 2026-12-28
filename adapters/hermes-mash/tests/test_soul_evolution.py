"""Tests for dual-section SOUL.md seeding, evolution extraction, and letter voice shaping."""

import asyncio
from datetime import datetime, timedelta, timezone
import importlib.util
import io
import json
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import types
import unittest
from unittest.mock import AsyncMock, patch

from fixtures import PERSONA, PROFILE, ROLE
from hermes_mash.__main__ import init_soul
from hermes_mash.generation import grounded_context
from hermes_mash.hermes import prompt_for
from hermes_mash.patrol import save_diary
from hermes_mash.soul import (
    ANCHOR_END,
    ANCHOR_START,
    DEFAULT_EVOLVING_PLACEHOLDER,
    LEGACY_EVOLVING_PLACEHOLDER,
    LOCAL_SEED_NAME,
    EVOLVING_END,
    EVOLVING_START,
    MASH_SOUL_TEMPLATE,
    MEMORY_ENTRY_DELIMITER,
    ensure_soul_file,
    extract_evolving_soul,
    read_evolving_soul,
    read_global_memory,
)
from hermes_mash.state import Fault, State

REPO_TEMPLATE = Path(__file__).resolve().parents[1] / "SOUL.mash.md"
BOOTSTRAP_PATH = Path(__file__).resolve().parents[3] / "tools" / "scripts" / "mash-hermes" / "mash_bundle_bootstrap.py"
NOW = datetime(2026, 12, 20, 22, 30, tzinfo=timezone(timedelta(hours=9)))


class SoulEvolutionTests(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.tmp_path = Path(directory.name)

    def test_checked_in_soul_template_matches_runtime_seed_and_starts_silent(self):
        text = REPO_TEMPLATE.read_text(encoding="utf-8")
        self.assertEqual(text, MASH_SOUL_TEMPLATE)
        self.assertIn(ANCHOR_START, text)
        self.assertIn(ANCHOR_END, text)
        self.assertIn(EVOLVING_START, text)
        self.assertIn(EVOLVING_END, text)
        self.assertEqual(extract_evolving_soul(text), "")

    def test_ensure_soul_file_preserves_evolved_content_unless_forced(self):
        self.assertTrue(ensure_soul_file(self.tmp_path))
        soul_path = self.tmp_path / "SOUL.md"
        evolved = MASH_SOUL_TEMPLATE.replace(
            DEFAULT_EVOLVING_PLACEHOLDER,
            "- 前辈深夜推导卡壳时喜欢先把边界条件列出来，不喜欢被催促休息。",
        )
        soul_path.write_text(evolved, encoding="utf-8")
        self.assertFalse(ensure_soul_file(self.tmp_path))
        self.assertEqual(soul_path.read_text(encoding="utf-8"), evolved)
        self.assertIn("边界条件", read_evolving_soul(self.tmp_path))

        self.assertTrue(ensure_soul_file(self.tmp_path, overwrite=True))
        self.assertEqual(soul_path.read_text(encoding="utf-8"), MASH_SOUL_TEMPLATE)
        self.assertEqual(read_evolving_soul(self.tmp_path), "")

    def test_profile_local_seed_is_used_only_for_initialization_or_explicit_reset(self):
        original = MASH_SOUL_TEMPLATE.replace("Companion profile", "Synthetic custom role")
        seed_path = self.tmp_path / LOCAL_SEED_NAME
        seed_path.write_text(original, encoding="utf-8")
        self.assertTrue(ensure_soul_file(self.tmp_path))
        target = self.tmp_path / "SOUL.md"
        self.assertEqual(target.read_text(encoding="utf-8"), original)
        evolved = original.replace(DEFAULT_EVOLVING_PLACEHOLDER, "Synthetic note")
        target.write_text(evolved, encoding="utf-8")
        seed_path.write_text("invalid seed", encoding="utf-8")
        self.assertFalse(ensure_soul_file(self.tmp_path))
        with self.assertRaises(Fault):
            ensure_soul_file(self.tmp_path, overwrite=True)
        self.assertEqual(target.read_text(encoding="utf-8"), evolved)
        seed_path.write_text(original, encoding="utf-8")
        self.assertTrue(ensure_soul_file(self.tmp_path, overwrite=True))
        self.assertEqual(target.read_text(encoding="utf-8"), original)

    def test_invalid_local_seed_does_not_create_profile_and_legacy_placeholder_is_silent(self):
        seed_path = self.tmp_path / LOCAL_SEED_NAME
        seed_path.write_bytes(b"x" * 65537)
        with self.assertRaises(Fault):
            ensure_soul_file(self.tmp_path)
        self.assertFalse((self.tmp_path / "SOUL.md").exists())
        legacy = MASH_SOUL_TEMPLATE.replace(DEFAULT_EVOLVING_PLACEHOLDER, LEGACY_EVOLVING_PLACEHOLDER)
        self.assertEqual(extract_evolving_soul(legacy), "")

    def test_init_soul_cli_helper_respects_force_flag(self):
        with patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}):
            buf = io.StringIO()
            with patch("sys.stdout", buf):
                init_soul(force=False)
            self.assertEqual(json.loads(buf.getvalue()), {"soul_written": True})
            (self.tmp_path / "SOUL.md").write_text("custom evolved soul", encoding="utf-8")

            buf = io.StringIO()
            with patch("sys.stdout", buf):
                init_soul(force=False)
            self.assertEqual(json.loads(buf.getvalue()), {"soul_written": False})
            self.assertEqual((self.tmp_path / "SOUL.md").read_text(encoding="utf-8"), "custom evolved soul")

            buf = io.StringIO()
            with patch("sys.stdout", buf):
                init_soul(force=True)
            self.assertEqual(json.loads(buf.getvalue()), {"soul_written": True})
            self.assertEqual((self.tmp_path / "SOUL.md").read_text(encoding="utf-8"), MASH_SOUL_TEMPLATE)

    def test_bundle_bootstrap_install_seeds_soul_without_clobbering_evolution(self):
        hermes_cli = types.ModuleType("hermes_cli")
        hermes_cli_config = types.ModuleType("hermes_cli.config")
        hermes_cli_config.save_config = lambda *_args, **_kwargs: None
        with patch.dict(
            sys.modules,
            {"hermes_cli": hermes_cli, "hermes_cli.config": hermes_cli_config},
        ), patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}), patch(
            "hermes_mash.patrol.install_cron", lambda *_a, **_k: None
        ), patch(
            "hermes_mash.settings.hermes_home", lambda: self.tmp_path
        ):
            spec = importlib.util.spec_from_file_location("mash_bundle_bootstrap_soul_test", BOOTSTRAP_PATH)
            bootstrap = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(bootstrap)
            bootstrap.install({})
            soul_path = self.tmp_path / "SOUL.md"
            self.assertTrue(soul_path.is_file())
            soul_path.write_text("evolved-by-mash", encoding="utf-8")
            bootstrap.install({})
            self.assertEqual(soul_path.read_text(encoding="utf-8"), "evolved-by-mash")

    def test_evolving_extraction_redacts_private_data_and_supports_fallback_heading(self):
        with patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}), patch(
            "hermes_mash.settings.hermes_home", lambda: self.tmp_path
        ):
            raw = f"""# Mash
{ANCHOR_START}
Anchor rule that must not enter diary soulEvolution.
{ANCHOR_END}
{EVOLVING_START}
<!-- internal note -->
前辈读论文时习惯先看实验表格；私密路径 C:\\Users\\senpai\\secret.pdf 和邮箱 test@example.org 以及 sk-1234567890abcdef 不得外泄。
{EVOLVING_END}
"""
            (self.tmp_path / "SOUL.md").write_text(raw, encoding="utf-8")
            extracted = read_evolving_soul()
            self.assertIn("先看实验表格", extracted)
            self.assertNotIn("Anchor rule", extracted)
            self.assertNotIn("secret.pdf", extracted)
            self.assertNotIn("test@example.org", extracted)
            self.assertNotIn("sk-1234567890abcdef", extracted)

            fallback = """# 玛修
## 核心设定
不应提取这段。

## 与前辈的默契（持续演进）
- 下午专注结束后更喜欢先聊两句轻松的话题再切回代码。

## 其他章节
不应提取这段。
"""
            (self.tmp_path / "SOUL.md").write_text(fallback, encoding="utf-8")
            fallback_extracted = read_evolving_soul()
            self.assertIn("先聊两句轻松的话题", fallback_extracted)
            self.assertNotIn("不应提取这段", fallback_extracted)

    def test_grounded_context_and_diary_receive_evolved_soul_only_for_mash(self):
        with patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}), patch(
            "hermes_mash.settings.hermes_home", lambda: self.tmp_path
        ):
            state = State(self.tmp_path / "state")
            evolved = MASH_SOUL_TEMPLATE.replace(
                DEFAULT_EVOLVING_PLACEHOLDER,
                "- 前辈写完一节设计稿后会习惯先跑一遍最小验证脚本，我也在学着帮他留意边界用例。",
            )
            (self.tmp_path / "SOUL.md").write_text(evolved, encoding="utf-8")

            mash_ctx = grounded_context(state, ROLE, PERSONA, PROFILE)
            paladin_ctx = grounded_context(state, "official.mash.paladin", PERSONA, PROFILE)
            other_ctx = grounded_context(state, "official.other", PERSONA, PROFILE)
            self.assertIn("留意边界用例", mash_ctx["soulEvolution"])
            self.assertEqual(paladin_ctx["soulEvolution"], mash_ctx["soulEvolution"])
            self.assertNotIn("soulEvolution", other_ctx)

            writer = AsyncMock()
            writer.generate.return_value = "今天前辈跑验证脚本的时候，我也跟着在心里核了一遍边界情况。"
            facts = {"todayMinutes": 30, "completedToday": ["验证脚本"]}
            self.assertTrue(asyncio.run(save_diary(state, ROLE, NOW, facts, writer)))
            instructions, payload = writer.generate.await_args.args
            self.assertIn("soulEvolution", instructions)
            self.assertIn("留意边界用例", payload["soulEvolution"])

    def test_prompt_for_adds_anti_report_letter_shaping_for_mash_roles(self):
        mash_prompt = prompt_for(PERSONA, PROFILE, [])
        self.assertIn("书信落笔原则", mash_prompt)
        self.assertIn("就事论事", mash_prompt)
        self.assertIn("〔核对完成〕", mash_prompt)
        self.assertIn("Do not repeat deleted or superseded claims as facts.", mash_prompt)
        self.assertIn("new fixture", mash_prompt)

        paladin_prompt = prompt_for({**PERSONA, "roleId": "official.mash.paladin"}, PROFILE, [])
        self.assertIn("书信落笔原则", paladin_prompt)

        other_prompt = prompt_for({**PERSONA, "roleId": "official.other"}, PROFILE, [])
        self.assertNotIn("书信落笔原则", other_prompt)

    def test_read_global_memory_parses_crlf_dedupes_filters_blocked_redacts_and_caps(self):
        memories = self.tmp_path / "memories"
        memories.mkdir()
        user_entries = [
            "偏好先看关键结论和取舍，不用过多寒暄。",
            "偏好先看关键结论和取舍，不用过多寒暄。",
            "[BLOCKED: USER.md entry contained threat pattern(s)]",
            "联系方式 test@example.org 路径 C:\\Users\\senpai\\notes.md 密钥 sk-1234567890abcdef https://example.org/p",
        ]
        (memories / "USER.md").write_bytes(MEMORY_ENTRY_DELIMITER.join(user_entries).replace("\n", "\r\n").encode("utf-8"))

        # 14 entries of ~150 chars each -> capped at max 12 entries and total <= 1400 chars
        agent_entries = [f"条目{i:02d}：" + ("x" * 140) for i in range(14)]
        (memories / "MEMORY.md").write_text(MEMORY_ENTRY_DELIMITER.join(agent_entries), encoding="utf-8")

        with patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}), patch(
            "hermes_mash.settings.hermes_home", lambda: self.tmp_path
        ):
            data = read_global_memory()
        self.assertEqual(len(data["userProfile"]), 2)
        self.assertEqual(data["userProfile"][0], "偏好先看关键结论和取舍，不用过多寒暄。")
        redacted = data["userProfile"][1]
        for secret in ("test@example.org", "notes.md", "sk-1234567890abcdef", "https://example.org/p"):
            self.assertNotIn(secret, redacted)
        self.assertTrue(all(not item.startswith("[BLOCKED:") for item in data["userProfile"]))

        self.assertLessEqual(len(data["agentMemory"]), 12)
        self.assertLessEqual(sum(len(item) for item in data["agentMemory"]), 1400)
        self.assertTrue(data["agentMemory"][0].startswith("条目02："))

    def test_read_global_memory_respects_hermes_config_flags_and_hermetic_guard(self):
        memories = self.tmp_path / "memories"
        memories.mkdir()
        (memories / "USER.md").write_text("用户偏好条目", encoding="utf-8")
        (memories / "MEMORY.md").write_text("全局记忆条目", encoding="utf-8")

        env_without_home = {k: v for k, v in os.environ.items() if k != "HERMES_HOME"}
        with patch.dict(os.environ, env_without_home, clear=True):
            self.assertEqual(read_global_memory(), {})

        (self.tmp_path / "config.yaml").write_text(
            "memory:\n  memory_enabled: false\n  user_profile_enabled: true\n",
            encoding="utf-8",
        )
        self.assertEqual(read_global_memory(self.tmp_path), {"userProfile": ["用户偏好条目"]})

        (self.tmp_path / "config.yaml").write_text(
            "memory:\n  memory_enabled: true\n  user_profile_enabled: false\n",
            encoding="utf-8",
        )
        self.assertEqual(read_global_memory(self.tmp_path), {"agentMemory": ["全局记忆条目"]})

        (self.tmp_path / "config.yaml").write_text(
            "memory:\n  memory_enabled: false\n  user_profile_enabled: false\n",
            encoding="utf-8",
        )
        self.assertEqual(read_global_memory(self.tmp_path), {})

    def test_grounded_context_and_diary_receive_global_memory_only_for_mash(self):
        memories = self.tmp_path / "memories"
        memories.mkdir()
        (memories / "USER.md").write_text("前辈喜欢先讨论架构取舍再动手。", encoding="utf-8")
        (memories / "MEMORY.md").write_text("本周在推进 Journal V5 晚间手记衔接。", encoding="utf-8")

        with patch.dict(os.environ, {"HERMES_HOME": str(self.tmp_path)}), patch(
            "hermes_mash.settings.hermes_home", lambda: self.tmp_path
        ):
            state = State(self.tmp_path / "state")
            mash_ctx = grounded_context(state, ROLE, PERSONA, PROFILE)
            paladin_ctx = grounded_context(state, "official.mash.paladin", PERSONA, PROFILE)
            other_ctx = grounded_context(state, "official.other", PERSONA, PROFILE)
            self.assertEqual(mash_ctx["globalMemory"]["userProfile"], ["前辈喜欢先讨论架构取舍再动手。"])
            self.assertEqual(mash_ctx["globalMemory"]["agentMemory"], ["本周在推进 Journal V5 晚间手记衔接。"])
            self.assertEqual(paladin_ctx["globalMemory"], mash_ctx["globalMemory"])
            self.assertNotIn("globalMemory", other_ctx)

            writer = AsyncMock()
            writer.generate.return_value = "今晚记下了前辈先权衡架构再动手的习惯。"
            facts = {"todayMinutes": 35, "completedToday": ["确认方案 C"]}
            self.assertTrue(asyncio.run(save_diary(state, ROLE, NOW, facts, writer)))
            instructions, payload = writer.generate.await_args.args
            self.assertIn("globalMemory", instructions)
            self.assertEqual(payload["globalMemory"]["agentMemory"], ["本周在推进 Journal V5 晚间手记衔接。"])


if __name__ == "__main__":
    unittest.main()
