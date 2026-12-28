import hashlib
import io
import wave

import pytest
from tools.scripts import prepare_mash_interaction_voice as voice


def test_daily_keeps_pilot_and_binds_nod_to_the_short_reply():
    assert len(voice.PILOT) == 5
    assert voice.PILOT.items() <= voice.DAILY.items()
    assert voice.DAILY["M22"] == ("Servants_800100", 15, "0_B180")
    assert set(voice.DAILY) - set(voice.PILOT) == {"M02", "M03", "M04", "M09", "M22"}


def test_letter_voices_preserve_the_daily_selection_and_bind_the_exact_streams():
    assert voice.DAILY.items() <= voice.SOCIAL.items()
    assert {key: value for key, value in voice.SOCIAL.items() if key not in voice.DAILY} == {
        "M36": ("ChrVoice_9000004", 131, "0_A3101"),
        "M37": ("ChrVoice_9000002", 139, "0_A1140"),
        "M40": ("ChrVoice_800100", 25, "0_H092"),
    }


def test_full_interactions_keep_social_and_add_the_ten_missing_streams():
    assert voice.SOCIAL.items() <= voice.FULL.items()
    assert set(voice.FULL) - set(voice.SOCIAL) == {
        "M07", "M10", "M13", "M15", "M16", "M19", "M21", "M24", "M29", "M35"}
    assert len(set(voice.FULL.values())) == 23


def test_crop_exact_and_reject_wrong_stream():
    raw = b'\xff\x01' * 60000
    sha = hashlib.sha256(raw).hexdigest()
    result = voice.clip(raw, sha, 0, 1.12, 60000)
    with wave.open(io.BytesIO(result)) as f:
        assert f.getnframes() == 49392
        assert f.readframes(1) == b'\xff\x01'
        f.setpos(49391)
        assert f.readframes(1) == b'\0\0'
    with pytest.raises(ValueError):
        voice.clip(b'\0' * 120000, sha, 0, 1.12, 60000)
    with pytest.raises(ValueError):
        voice.clip(raw, sha, 1, 2, 60000)


def test_existing_library_preserved(tmp_path):
    (tmp_path / "index.json").write_text("old")
    with pytest.raises(FileExistsError):
        voice.save(tmp_path, {})
    assert (tmp_path / "index.json").read_text() == "old"


def test_same_named_stream_must_match_bank_and_one_based_number():
    rows = [{"音频包": "B", "流名": "test", "流序号（从1起）": str(i)} for i in (1, 2)]
    assert voice.select(rows, "B", 2, "test") is rows[1]
    for bank, number in (("B", 0), ("A", 2)):
        with pytest.raises(ValueError):
            voice.select(rows, bank, number, "test")


def test_dialogue_is_a_separate_set_including_message_and_long_replies():
    assert set(voice.DIALOGUE) == {f"D{i:02d}" for i in range(1, 21)}
    assert not set(voice.DIALOGUE).intersection(voice.FULL)
    assert voice.DIALOGUE["D05"][:3] == ("CampaignVoice_800100", 12, "Vo001_3005_002")
    assert voice.DIALOGUE["D09"][3:5] == (0, 167900)
    assert voice.DIALOGUE["D16"][3:5] == (3528, 57771)
    assert len({row[:3] for row in voice.DIALOGUE.values()}) == 20


def test_dialogue_keeps_exact_samples_and_only_attenuates_the_approved_excerpt():
    raw = b"\x03\x01" + b"\x10\x27" * 167900 + b"\x03\x01"
    h = hashlib.sha256(raw).hexdigest()
    result = voice.dialogue_clip(raw, h, 167902, 1, 167901, -6)
    with wave.open(io.BytesIO(result)) as f:
        assert f.getparams()[:4] == (1, 2, 44100, 167900)
        assert f.readframes(167900) == (5012).to_bytes(2, "little") * 167900
    for source, size, lo, hi, gain in [
            (raw, 167902, -1, 2, -3), (raw, 167902, 0, 167903, -3),
            (raw, 1, 0, 1, 0), (raw, 167902, 1, 1, -2), (raw, 167902, 0, 1, 1),
            (raw[::-1], 167902, 1, 2, 0), (raw, 167902, 1, 2, float("nan"))]:
        with pytest.raises(ValueError):
            voice.dialogue_clip(source, h, size, lo, hi, gain)
    too_long = bytes(176401 * 2)
    with pytest.raises(ValueError, match="Invalid dialogue cut"):
        voice.dialogue_clip(too_long, hashlib.sha256(too_long).hexdigest(), 176401, 0, 176401, -6)
    with pytest.raises(ValueError):
        voice.clip(raw, h, 0, 3.5, 167902)
