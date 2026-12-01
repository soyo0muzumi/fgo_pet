"""Run the shipping entry point with a temporary home and synthetic Hermes HTTP service."""

import asyncio
import logging
import os

from fixtures import HermesMock, host
from hermes_mash.__main__ import run
from hermes_mash.stage import stage_root


async def main():
    fixture = HermesMock()
    root = stage_root()
    home = root / "synthetic-hermes"
    home.mkdir()
    os.environ["HERMES_HOME"] = str(home)
    async with host(fixture.app) as base:
        config = {"platforms": {"api_server": {"extra": {"port": int(base.rsplit(":", 1)[1]),
                                                          "key": "synthetic-key"}}}}
        await run(config)


if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO, format="%(message)s")
    asyncio.run(main())
