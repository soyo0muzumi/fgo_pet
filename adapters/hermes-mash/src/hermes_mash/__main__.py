"""Hermes-native configuration and Stage adapter entry points."""

import argparse
import asyncio
import json
import logging
import sys

import aiohttp

from .adapter import Adapter
from .generation import Generator
from .hermes import Gateway, native_tts
from .settings import data_root, gateway_config, hermes_home, native_config, settings
from .stage import audit, discover, stage_root
from .state import Fault, State


async def run(config, *, doctor=False):
    local = settings(config)
    base, key = gateway_config(config)
    async with aiohttp.ClientSession(timeout=aiohttp.ClientTimeout(total=12), trust_env=False) as http:
        gateway = Gateway(http, base, key)
        if doctor:
            result = await gateway.json("GET", "/v1/models")
            if not isinstance(result.get("data"), list):
                raise Fault("HERMES_GATEWAY_UNAVAILABLE")
            try:
                discover(stage_root())
            except (OSError, Fault, ValueError, KeyError):
                stage = "offline"
            else:
                stage = "discoverable"
            print(json.dumps({"gateway": "authenticated", "stage": stage,
                              "mcp_configured": "mash-desk-kit" in config.get("mcp_servers", {}),
                              "tts_mode": local.get("tts_mode", "off"),
                              "tts_provider_configured": bool(config.get("tts", {}).get("provider"))}))
            return
        generator = Generator(http, local["generation_profile"], (base, key)) if local.get("generation_profile") else None
        adapter = Adapter(http, stage_root(), State(data_root()),
                          gateway, local, native_tts, generator=generator)
        await adapter.run()


def install():
    """Opt-in registration in the active Hermes profile."""
    from hermes_cli.config import save_config
    from .patrol import install_cron
    from .soul import ensure_soul_file

    config = native_config()
    servers = config.setdefault("mcp_servers", {})
    entry = {"command": sys.executable, "args": ["-m", "hermes_mash.mcp_server"],
             "env": {"HERMES_HOME": str(hermes_home())}}
    existing = servers.get("mash-desk-kit")
    if existing and existing != entry:
        raise Fault("MCP_CONFIG_CONFLICT")
    servers["mash-desk-kit"] = entry
    home = hermes_home()
    install_cron(home, settings(config))
    soul_seeded = ensure_soul_file(home)
    save_config(config, merge_existing=True)
    print(json.dumps({"mcp_configured": True, "cron_configured": True, "soul_seeded": soul_seeded}))


def init_soul(*, force=False):
    """Seed or explicitly reset SOUL.md in the active Hermes profile."""
    from .soul import ensure_soul_file

    written = ensure_soul_file(hermes_home(), overwrite=force)
    print(json.dumps({"soul_written": written}))


def main():
    parser = argparse.ArgumentParser(prog="hermes-mash")
    parser.add_argument("command", choices=["run", "doctor", "install", "init-soul"], nargs="?", default="run")
    parser.add_argument("--force", action="store_true", help="Overwrite an existing SOUL.md when running init-soul")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO, format="%(message)s", stream=sys.stderr)
    try:
        if args.command == "install":
            install()
        elif args.command == "init-soul":
            init_soul(force=args.force)
        else:
            asyncio.run(run(native_config(), doctor=args.command == "doctor"))
        return 0
    except KeyboardInterrupt:
        return 0
    except (Fault, OSError, ValueError, KeyError, TypeError, ImportError) as error:
        audit("adapter", "failed", code=error.error["code"] if isinstance(error, Fault)
              else "ADAPTER_START_FAILED")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
