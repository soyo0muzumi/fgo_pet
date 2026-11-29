"""Manage the isolated bundle's MCP and Cron registration and adapter startup."""
import asyncio
import os
from pathlib import Path
import sys

from hermes_cli.config import save_config
from hermes_mash.__main__ import run
from hermes_mash.patrol import install_cron
from hermes_mash.settings import hermes_home, native_config, settings


def install(config):
    servers = config.setdefault("mcp_servers", {})
    existing = servers.get("mash-desk-kit")
    old_python = Path(existing.get("command", "")) if isinstance(existing, dict) else None
    owned = old_python and existing.get("args") == ["-m", "hermes_mash.mcp_server"] and (
        old_python.parent.parent.name.lower() == "hermes"
        and old_python.parent.parent.parent.name.lower() == "runtime"
    )
    if not existing or owned:
        servers["mash-desk-kit"] = {
            "command": str(Path(sys.executable).with_name("python.exe")),
            "args": ["-m", "hermes_mash.mcp_server"],
            "env": {
                "HERMES_HOME": str(hermes_home()),
                "PYTHONPATH": os.environ["PYTHONPATH"],
                **({"FGO_PET_STAGE_ROOT": os.environ["FGO_PET_STAGE_ROOT"]} if os.environ.get("FGO_PET_STAGE_ROOT") else {}),
            },
        }
        save_config(config, merge_existing=True)
    install_cron(hermes_home(), settings(config))


if __name__ == "__main__":
    config = native_config()
    if sys.argv[1:] == ["run"]:
        extra = config.setdefault("platforms", {}).setdefault("api_server", {}).setdefault("extra", {})
        extra["port"] = int(os.environ["MASH_BUNDLE_GATEWAY_PORT"])
        extra["key"] = os.environ["MASH_BUNDLE_GATEWAY_KEY"]
        asyncio.run(run(config))
    else:
        install(config)
