"""Bounded Stage WAV cache and cancellable speech preparation."""

import asyncio
from contextlib import suppress
from pathlib import Path
from tempfile import TemporaryDirectory
import time
import wave

from .hermes import clean_speech
from .stage import audit
from .state import Fault, new_id, safe_path


class VoiceSessionAdapter:
    async def handle(self, action, payload):
        raise Fault("CAPABILITY_NOT_SUPPORTED")


class Speech:
    def __init__(self, stage_root, synthesize):
        self.cache = stage_root / "runtime" / "tts-cache"
        self.synthesize = synthesize
        self.pending = {}
        self.published = {}

    async def prepare(self, role, text):
        text = clean_speech(text)
        if not text:
            return None
        speech_id = new_id("sp")
        task = asyncio.create_task(self._write(role, speech_id, text))
        self.pending[speech_id] = (role, task)
        try:
            return await task
        except asyncio.CancelledError:
            if asyncio.current_task().cancelling():
                raise
            return None
        except (Fault, OSError, TimeoutError, ValueError, wave.Error, EOFError):
            audit("speech", "failed", code="HERMES_TTS_FAILED")
            return None
        finally:
            self.pending.pop(speech_id, None)

    async def _write(self, role, speech_id, text):
        safe_path(self.cache).mkdir(parents=True, exist_ok=True)
        with TemporaryDirectory(prefix="mash-tts-") as sandbox:
            temp = Path(sandbox) / "result.wav"
            audit("speech", "started", request_id=speech_id)
            await self.synthesize(text, temp)
            if not 44 <= temp.stat().st_size <= 32 * 1024 * 1024:
                raise Fault("AUDIO_FORMAT_UNSUPPORTED")
            with wave.open(str(temp), "rb") as stream:
                if (stream.getcomptype() != "NONE" or not stream.getnframes() or
                        stream.getsampwidth() != 2 or stream.getnchannels() not in {1, 2}):
                    raise Fault("AUDIO_FORMAT_UNSUPPORTED")
            final = self.cache / (speech_id + ".wav")
            with final.open("xb") as destination:
                try:
                    destination.write(temp.read_bytes())
                except BaseException:
                    destination.close()
                    final.unlink(missing_ok=True)
                    raise
        self.published[speech_id] = role
        self.prune()
        return {"speechId": speech_id, "format": "wav", "filePath": str(final), "interruptible": True}

    def interrupt(self, role, speech_id=None):
        for key, (owner, task) in list(self.pending.items()):
            if owner == role and (speech_id is None or speech_id == key):
                task.cancel()
        for key, owner in list(self.published.items()):
            if owner == role and (speech_id is None or speech_id == key):
                self.discard(key)

    def discard(self, key):
        self.published.pop(key, None)
        with suppress(OSError):
            safe_path(self.cache / (key + ".wav")).unlink(missing_ok=True)

    def prune(self):
        files = []
        for path in self.cache.glob("sp_*.wav"):
            if len(path.stem) == 35 and all(ch in "0123456789abcdef" for ch in path.stem[3:]):
                with suppress(OSError, Fault):
                    files.append((safe_path(path).stat().st_mtime, path.stem))
        visible = {key for _, key in files}
        for key in self.published.keys() - visible:
            self.published.pop(key)
        for index, (stamp, key) in enumerate(sorted(files, reverse=True)):
            if index >= 32 or time.time() - stamp > 86400:
                self.discard(key)
