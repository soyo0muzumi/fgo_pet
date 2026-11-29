"""Run the configured Hermes search provider with bounded output."""

import json
import sys
from contextlib import redirect_stdout


def main():
    output = sys.stdout
    with redirect_stdout(sys.stderr):
        from hermes_cli.env_loader import load_hermes_dotenv
        from tools.web_tools import web_search_tool

        load_hermes_dotenv()
        topic = sys.stdin.buffer.read(4096).decode("utf-8")
        result = json.loads(web_search_tool(query=topic, limit=3))
        if not result.get("success"):
            return 1
        rows = [{"title": str(row.get("title") or "")[:200], "url": str(row.get("url") or "")[:2048],
                 "body": str(row.get("description") or "")[:1000]}
                for row in (result.get("data") or {}).get("web", [])[:3] if isinstance(row, dict)]
    json.dump(rows, output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
