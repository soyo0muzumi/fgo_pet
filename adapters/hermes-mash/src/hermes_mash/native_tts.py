"""Subprocess boundary for the installed Hermes synthesis provider."""

from contextlib import redirect_stdout
import json
from pathlib import Path
import sys


def main():
    output = sys.stdout
    with redirect_stdout(sys.stderr):
        from hermes_cli.env_loader import load_hermes_dotenv
        from tools.tts_tool import text_to_speech_tool

        load_hermes_dotenv()
        destination = Path(sys.argv[1])
        text = sys.stdin.buffer.read(24000).decode("utf-8")
        result = json.loads(text_to_speech_tool(text=text, output_path=str(destination)))
        if not result.get("success"):
            return 1
        paths = result.get("file_paths") or [result.get("file_path")]
    json.dump(paths, output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
