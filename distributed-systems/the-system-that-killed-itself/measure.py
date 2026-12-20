"""One private Compose project, two foreground children and a loopback-only driver."""
import asyncio
import datetime
import hashlib
import json
import os
from pathlib import Path
import platform
import random
import secrets
import subprocess as sp
import sys
import time

import aiohttp

DESIGN = json.loads(Path("experiments/design.json").read_text())
GATEWAY = "http://127.0.0.1:51437/"
WORKER = "http://127.0.0.1:51436/health"
COMPOSE = ["docker", "compose", "-p", "quotes-" + secrets.token_hex(5)]
UTC = lambda: datetime.datetime.now(datetime.timezone.utc).isoformat()


def output(*args):
    return sp.check_output(args, text=True).strip()


def cgroup(service):
    pid = output("docker", "inspect", "-f", "{{.State.Pid}}", output(*COMPOSE, "ps", "-q", service))
    path = Path("/sys/fs/cgroup") / Path(f"/proc/{pid}/cgroup").read_text().strip().split("::")[1].lstrip("/")

    def read():
        ticks = dict(line.split() for line in (path / "cpu.stat").read_text().splitlines())
        return int(ticks["usage_usec"]) / 1e6, int((path / "memory.current").read_text())
    return read


def process(pid):
    def read():
        fields = Path(f"/proc/{pid}/stat").read_text().split()
        return sum(map(int, fields[13:15])) / os.sysconf("SC_CLK_TCK"), int(fields[23]) * os.sysconf("SC_PAGE_SIZE")
    return read


async def run(session, meters, name, policy, block):
    async def get(url):
        async with session.get(url) as r:
            r.raise_for_status()
            return await r.json(content_type=None)

    async with session.post(GATEWAY + "reset", json=policy) as r:
        r.raise_for_status()
        await r.read()
    begin = time.monotonic()
    epoch = UTC()
    elapsed = lambda: time.monotonic() - begin
    readings, requests = [], []
    done = False

    async def monitor():
        while True:
            (t, pending, ready), active = await asyncio.gather(get(GATEWAY+"health"), get(WORKER))
            readings.append([t, pending, ready, active, {k: read() for k, read in meters.items()}])
            if done and pending == 0:
                return
            if elapsed() > 45:
                raise TimeoutError("Drain exceeded limit")
            await asyncio.sleep(.1)

    async def call(target):
        sent = elapsed()
        row = await get(GATEWAY+"price")
        requests.append(row + [target * 1000, sent * 1000, elapsed() * 1000])

    async def user():
        while elapsed() < policy["seconds"]:
            await call(elapsed())

    watcher = asyncio.create_task(monitor())
    if policy["mode"] == "closed":
        await asyncio.gather(*(user() for _ in range(policy["users"])))
    else:
        jobs = []
        for i in range(policy["seconds"] * policy["rate"]):
            target = i / policy["rate"]
            await asyncio.sleep(max(0, target - elapsed()))
            jobs.append(asyncio.create_task(call(target)))
        await asyncio.gather(*jobs)
    done = True
    await watcher
    attempts = await get(GATEWAY+"raw")
    return dict(case=name, policy=policy, block=block, utc=epoch, requests=requests,
                attempts=attempts, readings=readings, load_end=os.getloadavg())


async def suite(folder, children):
    meters = {s: cgroup(s) for s in ("broker", "db", "cache")}
    meters.update({k: process(v.pid) for k, v in children.items()})
    meters["driver"] = process(os.getpid())
    async with aiohttp.ClientSession(timeout=aiohttp.ClientTimeout(total=4)) as session:
        for url in (WORKER, GATEWAY+"health"):
            for _ in range(100):
                try:
                    async with session.get(url) as resp:
                        resp.raise_for_status()
                        break
                except aiohttp.ClientConnectionError:
                    await asyncio.sleep(.1)
            else:
                raise RuntimeError("Lab failed to start")
        for size in (2,4,8):
            await run(session, meters, "warmup", DESIGN["default"] | dict(
                pool=size, seconds=1, tries=1, fault=False, rate=60), 0)
        rng = random.Random(DESIGN["seed"])
        for block in range(1, DESIGN["blocks"] + 1):
            order = list(DESIGN["cases"])
            rng.shuffle(order)
            for name in order:
                policy = DESIGN["default"] | DESIGN["cases"][name]
                result = await run(session, meters, name, policy, block)
                (folder / f"{block}-{name}.json").write_text(json.dumps(result, separators=(',', ':')) + "\n")
                print(block, name, len(result["requests"]), len(result["attempts"]),
                      round(result["readings"][-1][0]), flush=True)


def main():
    if len(sys.argv) != 2 or not sys.platform.startswith("linux"):
        sys.exit("Use Python on Linux with cgroup v2. Supply a fresh output directory.")
    folder = Path(sys.argv[1])
    folder.mkdir(parents=True, exist_ok=False)
    os.environ["LAB_KEY"] = secrets.token_hex(24)
    children = {}
    try:
        sp.run(COMPOSE + ["up", "--wait", "--wait-timeout", "90"], check=True)
        info = dict(utc=UTC(), os=platform.freedesktop_os_release()["PRETTY_NAME"],
                    kernel=platform.release(), arch=platform.machine(), cpus=os.cpu_count(),
                    model=next(s.split(":")[1].strip() for s in Path("/proc/cpuinfo").read_text().splitlines()
                               if s.startswith("model name")), load_start=os.getloadavg(),
                    python=platform.python_version(), node=output("node", "--version"),
                    sdk=output("dotnet","--version"), docker=output("docker","version","--format","{{.Server.Version}}"),
                    compose=output("docker","compose","version","--short"),
                    runtimes=[s.split(" [")[0] for s in output("dotnet","--list-runtimes").splitlines()],
                    db=output(*COMPOSE,"exec","-T","db","postgres","-V"),
                    cache=output(*COMPOSE,"exec","-T","cache","redis-server","--version").split()[2],
                    broker=output(*COMPOSE,"exec","-T","broker","rabbitmqctl","version"),
                    sources={str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in
                             [Path("measure.py"),Path("docker-compose.yml"),Path("requirements.txt"),
                              *Path("experiments").glob("*"),*Path("src").glob("*")] if p.is_file()})
        (folder / "machine.json").write_text(json.dumps(info, indent=2)+"\n")
        children["worker"] = sp.Popen(["dotnet","src/bin/Release/net10.0/Quotes.dll"])
        children["gateway"] = sp.Popen(["node","--experimental-strip-types","src/gateway.ts"])
        asyncio.run(suite(folder, children))
    finally:
        for child in children.values():
            child.terminate()
            child.wait(timeout=10)
        sp.run(COMPOSE + ["down", "-v"], check=True)


if __name__ == "__main__":
    main()
