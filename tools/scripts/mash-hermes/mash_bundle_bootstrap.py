"""Manage the isolated bundle's MCP and Cron registration and adapter startup."""
import asyncio
from contextlib import suppress
import logging
import os
import json
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request

from hermes_cli.config import save_config
from hermes_mash.__main__ import run
from hermes_mash.patrol import install_cron
from hermes_mash.settings import hermes_home, native_config, settings
from hermes_mash.stage import audit
from ruamel.yaml import YAML

MANAGED_PROFILE = "mash-bundle-generation"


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
                **({"FGO_PET_STAGE_ROOT": os.environ["FGO_PET_STAGE_ROOT"]} if os.environ.get("FGO_PET_STAGE_ROOT") else {}),
            },
        }
        config_path = hermes_home() / "config.yaml"
        is_flow = False
        if config_path.is_file():
            with suppress(OSError):
                is_flow = config_path.read_text(encoding="utf-8-sig").lstrip().startswith("{")
        if is_flow:
            merged = YAML(typ="safe").load(config_path.read_text(encoding="utf-8-sig")) or {}
            merged.setdefault("mcp_servers", {})["mash-desk-kit"] = servers["mash-desk-kit"]
            pending = config_path.with_name(".config-" + secrets.token_hex(8) + ".tmp")
            try:
                with pending.open("x", encoding="utf-8") as file:
                    YAML(typ="safe").dump(merged, file)
                pending.replace(config_path)
            finally:
                pending.unlink(missing_ok=True)
        else:
            save_config(config, merge_existing=True)
    install_cron(hermes_home(), settings(config))
    with suppress(ImportError):
        from hermes_mash.soul import ensure_soul_file
        ensure_soul_file(hermes_home())


def reserve_port(exclude):
    for _ in range(8):
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
            if port != exclude:
                return port
    raise OSError("Unable to allocate a distinct generation port")


def generation_config(model, port, key):
    return {
        "model": {name: model[name] for name in ("default", "provider", "base_url", "api_mode") if name in model},
        "platforms": {"api_server": {"enabled": True, "extra": {
            "host": "127.0.0.1", "port": port, "key": key, "model_name": MANAGED_PROFILE,
        }}},
        "platform_toolsets": {"api_server": []},
        "gateway": {"standalone": True, "multiplex_profiles": False},
        "agent": {"max_turns": 1},
        "memory": {"memory_enabled": False, "user_profile_enabled": False},
    }


def prepare_generation(config, primary_port):
    if settings(config).get("generation_profile") != MANAGED_PROFILE:
        return None
    model = config.get("model")
    if isinstance(model, str):
        model = {"default": model}
    if not isinstance(model, dict) or not model.get("default"):
        return None
    home = hermes_home()
    folder = home / "profiles" / MANAGED_PROFILE
    marker = folder / ".fgo-pet-bundle-owned"
    if (home / "profiles").is_symlink() or folder.is_symlink() or marker.is_symlink():
        return None
    if folder.exists() and not marker.is_file():
        return None
    folder.mkdir(parents=True, exist_ok=True)
    marker.touch(exist_ok=True)
    config_path = folder / "config.yaml"
    if config_path.is_symlink():
        return None
    port, key = reserve_port(primary_port), secrets.token_urlsafe(32)
    pending = folder / (".config-" + secrets.token_hex(8) + ".tmp")
    try:
        with pending.open("x", encoding="utf-8") as file:
            YAML(typ="safe").dump(generation_config(model, port, key), file)
        pending.replace(config_path)
    finally:
        pending.unlink(missing_ok=True)

    # The generation process receives only the configured provider's API-key
    # variables. It does not inherit the primary profile's .env or account files.
    from hermes_cli.auth import PROVIDER_REGISTRY
    from hermes_cli.config import get_env_value_prefer_dotenv
    provider = PROVIDER_REGISTRY.get(model.get("provider"))
    if provider is None:
        credentials = ("OPENAI_API_KEY",) if model.get("base_url") else ()
    else:
        credentials = provider.api_key_env_vars
    inherited = {"SYSTEMROOT", "WINDIR", "COMSPEC", "PATH", "PATHEXT", "TEMP", "TMP",
                 "USERPROFILE", "APPDATA", "LOCALAPPDATA", "HERMES_NO_TELEMETRY",
                 "PYTHONNOUSERSITE", "PYTHONPYCACHEPREFIX"}
    env = {name: value for name, value in os.environ.items() if name.upper() in inherited}
    env.update({name: value for name in credentials if (value := get_env_value_prefer_dotenv(name))})
    env.update(HERMES_HOME=str(folder),
               HERMES_GATEWAY_LOCK_DIR=str(folder / "gateway-locks"),
               GATEWAY_MULTIPLEX_PROFILES="false",
               API_SERVER_HOST="127.0.0.1",
               API_SERVER_PORT=str(port),
               API_SERVER_KEY=key)
    return env


def has_configured_provider(home, config):
    """Return True when config.yaml, auth.json, or .env configures a usable provider."""
    model = config.get("model") if isinstance(config, dict) else None
    if isinstance(model, str) and model.strip():
        return True
    if isinstance(model, dict) and any(
        isinstance(model.get(key), str) and model.get(key).strip()
        for key in ("default", "provider", "base_url", "api_key")
    ):
        return True

    try:
        auth = json.loads((home / "auth.json").read_text(encoding="utf-8-sig"))
    except (OSError, ValueError, TypeError):
        auth = None
    if isinstance(auth, dict):
        if str(auth.get("active_provider") or "").strip():
            return True
        providers = auth.get("providers")
        if isinstance(providers, dict) and any(
            isinstance(entry, dict) and entry and entry.get("logged_in") is not False
            for entry in providers.values()
        ):
            return True

    provider_vars = {
        "OPENROUTER_API_KEY",
        "OPENAI_API_KEY",
        "ANTHROPIC_API_KEY",
        "ANTHROPIC_TOKEN",
        "OPENAI_BASE_URL",
    }
    try:
        from hermes_cli.auth import PROVIDER_REGISTRY
        for entry in PROVIDER_REGISTRY.values():
            provider_vars.update(getattr(entry, "api_key_env_vars", ()) or ())
    except (ImportError, AttributeError):
        pass

    try:
        env_text = (home / ".env").read_text(encoding="utf-8-sig")
    except OSError:
        env_text = ""
    for raw_line in env_text.splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#"):
            continue
        if line.startswith("export ") or line.startswith("export\t"):
            line = line[6:].lstrip()
        if "=" not in line:
            continue
        key, value = line.split("=", 1)
        key = key.strip()
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] and value[0] in ("'", '"'):
            value = value[1:-1].strip()
        if not value:
            continue
        if key in provider_vars or (
            key.endswith("_API_KEY") and key not in {"API_SERVER_KEY", "MASH_BUNDLE_GATEWAY_KEY"}
        ):
            return True

    return False


def setup_stamp(home):
    def stamp(path):
        try:
            stat = path.stat()
            return stat.st_mtime_ns, stat.st_size
        except FileNotFoundError:
            return None
    return tuple(stamp(home / file) for file in ("config.yaml", ".env", "auth.json"))


def stop_processes(children):
    for child in reversed(children):
        if child.poll() is None:
            if os.name == "nt" and isinstance(getattr(child, "pid", None), int):
                with suppress(OSError):
                    subprocess.run(
                        ["taskkill", "/PID", str(child.pid), "/T", "/F"],
                        creationflags=subprocess.CREATE_NO_WINDOW,
                        stdout=subprocess.DEVNULL,
                        stderr=subprocess.DEVNULL,
                        check=False,
                    )
            if child.poll() is None:
                with suppress(OSError):
                    child.terminate()
        try:
            child.wait(timeout=5)
        except subprocess.TimeoutExpired:
            with suppress(OSError):
                child.kill()
            with suppress(OSError, subprocess.TimeoutExpired):
                child.wait(timeout=5)


def wait_for_gateway(port, key, home, stamp, process, timeout=180.0):
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    detailed_url = f"http://127.0.0.1:{port}/health/detailed"
    health_url = f"http://127.0.0.1:{port}/health"
    headers = {"Authorization": f"Bearer {key}"}
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if process.poll() is not None or setup_stamp(home) != stamp:
            return False
        try:
            with opener.open(urllib.request.Request(detailed_url, headers=headers), timeout=1.5) as response:
                if response.status == 200:
                    body = json.loads(response.read().decode("utf-8"))
                    api_state = (body.get("platforms") or {}).get("api_server", {}).get("state")
                    if body.get("gateway_state") == "running" and (api_state is None or api_state == "connected"):
                        return True
        except urllib.error.HTTPError as err:
            if err.code == 404:
                try:
                    with opener.open(urllib.request.Request(health_url, headers=headers), timeout=1.0) as response:
                        if response.status == 200:
                            return True
                except (OSError, urllib.error.URLError):
                    pass
        except (OSError, urllib.error.URLError, ValueError):
            pass
        time.sleep(0.25)
    return False


def supervise():
    home = hermes_home()
    primary_port = int(os.environ["MASH_BUNDLE_GATEWAY_PORT"])
    primary_key = os.environ["MASH_BUNDLE_GATEWAY_KEY"]
    managed = []
    gateway_args = [sys.executable, "-m", "hermes_cli.main", "gateway", "run"]
    try:
        install(native_config())
        while True:
            stamp = setup_stamp(home)
            try:
                config = native_config()
                if not has_configured_provider(home, config):
                    audit("bundle.runtime", "started")
                    while setup_stamp(home) == stamp:
                        time.sleep(1)
                    continue
                generation = prepare_generation(config, primary_port)
                primary_env = dict(os.environ)
                primary_env["HERMES_GATEWAY_LOCK_DIR"] = str(home / "gateway-locks")
                primary_env["GATEWAY_MULTIPLEX_PROFILES"] = "false"
                primary = subprocess.Popen(gateway_args, env=primary_env)
                managed.append(primary)
                if not wait_for_gateway(primary_port, primary_key, home, stamp, primary):
                    if setup_stamp(home) == stamp:
                        audit("bundle.runtime", "failed", code="BUNDLE_COMPONENT_UNAVAILABLE")
                    continue
                managed.append(subprocess.Popen([sys.executable, __file__, "run"]))
                if generation:
                    managed.append(subprocess.Popen(gateway_args, env=generation))
                audit("bundle.runtime", "started")
                while setup_stamp(home) == stamp and all(child.poll() is None for child in managed):
                    time.sleep(1)
            except (OSError, ValueError, TypeError):
                audit("bundle.runtime", "failed", code="BUNDLE_COMPONENT_UNAVAILABLE")
            finally:
                stop_processes(managed)
                managed.clear()
            time.sleep(1)
    except KeyboardInterrupt:
        return


if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO, format="%(message)s", stream=sys.stderr)
    if sys.argv[1:] == ["supervise"]:
        supervise()
    elif sys.argv[1:] == ["run"]:
        config = native_config()
        if url := os.environ.get("MASH_BUNDLE_SETTINGS_URL"):
            adapter = config.setdefault("plugins", {}).setdefault("entries", {}).setdefault("hermes-mash", {}).setdefault("config", {})
            adapter.setdefault("settings_url", url)
            adapter.setdefault("workbench_url", url)
        extra = config.setdefault("platforms", {}).setdefault("api_server", {}).setdefault("extra", {})
        extra["port"] = int(os.environ["MASH_BUNDLE_GATEWAY_PORT"])
        extra["key"] = os.environ["MASH_BUNDLE_GATEWAY_KEY"]
        asyncio.run(run(config))
    else:
        install(native_config())
