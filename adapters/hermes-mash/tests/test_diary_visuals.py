"""Synthetic fixtures only. No Gateway, real journal or artwork required."""

import asyncio
from unittest.mock import AsyncMock

import pytest

from hermes_mash import generation


ROLE = "official.mash"
PERSONA = {"roleId": ROLE, "stickers": [{"intent": "letter_accent", "id": "mash_notebook"}]}
BODY = "纸角会不会挡住搭扣？"


@pytest.fixture
def catalog(monkeypatch):
    valid = {"kind": "doodle", "label": "纸角", "available": True}
    monkeypatch.setattr(generation, "DIARY_VISUALS", {ROLE: {
        "doodle.paper": valid,
        "doodle.empty": {**valid, "available": False},
        "doodle.mock": {**valid, "placeholder": True},
        "../invalid": valid,
    }})


@pytest.mark.parametrize("raw", [None, "SKIP", " skip ", "!!!", "a" * 1601, "[bad]", "https://example.org",
                                 "[[mash-sticker:mash_notebook]]\nSKIP", "邮箱 test@example.org"])
def test_writer_skips_invalid_drafts(raw):
    generator = AsyncMock()
    generator.generate.return_value = raw
    assert asyncio.run(generation.write_diary(generator, {})) is None
    generator.generate.assert_awaited_once()


def test_writer_has_no_catalog_or_inline_image_authority():
    generator = AsyncMock()
    generator.generate.return_value = "[[mash-sticker:mash_notebook]]\n" + BODY
    assert asyncio.run(generation.write_diary(generator, {"stickers": ["mash_notebook"]})) == BODY
    instructions, data = generator.generate.await_args.args
    assert "stickers" not in data
    assert all(rule in instructions for rule in ("memoryCorrections 优先", "其他 Agent", "不硬加比喻", "SKIP"))


def test_selection_is_role_bound_and_never_uses_chat_stickers(catalog):
    generator = AsyncMock()
    for persona, body in [({"roleId": "other"}, BODY), (PERSONA, "SKIP"), (PERSONA, "")]:
        assert asyncio.run(generation.select_diary_visual(generator, persona, body)) == {}
    generator.generate.assert_not_awaited()


def test_empty_inventory_skips_even_with_stickers(monkeypatch):
    monkeypatch.setattr(generation, "DIARY_VISUALS", {})
    generator = AsyncMock()
    assert asyncio.run(generation.select_diary_visual(generator, PERSONA, BODY)) == {}
    generator.generate.assert_not_awaited()


def test_supplement_does_not_expose_legacy_private_text(catalog):
    generator = AsyncMock()
    generator.generate.return_value = '{"assetId":null,"reason":"留白"}'
    legacy = "旧记录 test@example.org\n\n" + BODY
    assert asyncio.run(generation.select_diary_visual(generator, PERSONA, legacy)) == {}
    assert "test@example.org" not in generator.generate.await_args.args[1]["body"]


def test_independent_selection_receives_only_body_and_approved_candidates(catalog):
    generator = AsyncMock()
    generator.generate.return_value = '{"assetId":"doodle.paper","reason":"纸角的形状"}'
    assert asyncio.run(generation.select_diary_visual(generator, PERSONA, BODY)) == {"visualId": "doodle.paper"}
    _, data = generator.generate.await_args.args
    assert set(data) == {"body", "items"} and data["body"] == BODY
    assert [row["id"] for row in data["items"]] == ["doodle.paper"]


@pytest.mark.parametrize(("response", "result"), [
    ('{"assetId":null,"reason":"留白"}', "blank"),
    ('{"assetId":"doodle.empty","reason":"未入库"}', "failed"),
    ('{"assetId":"doodle.mock","reason":"占位"}', "failed"),
    ('{"assetId":"doodle.paper","reason":" "}', "failed"),
    ('{"assetId":"doodle.paper","reason":"x","body":"rewrite"}', "failed"),
    ('{"assetId":null,"assetId":"doodle.paper","reason":"x"}', "failed"),
    ('{"assetId":[],"reason":"x"}', "failed"),
    ("invalid", "failed"), (None, "failed"), (TimeoutError(), "failed"),
])
def test_selection_failure_and_voluntary_blank_are_distinct(catalog, response, result, monkeypatch):
    events = []
    monkeypatch.setattr(generation, "audit", lambda stage, outcome, **kw: events.append(outcome))
    generator = AsyncMock()
    generator.generate.side_effect = [response]
    assert asyncio.run(generation.select_diary_visual(generator, PERSONA, BODY)) == {}
    assert events[-1] == result
