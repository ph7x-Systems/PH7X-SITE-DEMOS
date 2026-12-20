"""Run both local benchmarks sequentially and retain every checked sample."""
import argparse
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import platform
from statistics import median
import subprocess

ROOT = Path(__file__).resolve().parent
SOURCES = ("measure.py", "node/benchmark.mjs", "csharp/RecordLoops.csproj", "csharp/Program.cs", "csharp/NuGet.Config")
SIZES = (10, 100, 1000, 100000, 1000000)


def run(*cmd):
    return subprocess.check_output(cmd, cwd=ROOT, text=True)


def hashes():
    return {f: hashlib.sha256((ROOT / f).read_bytes()).hexdigest() for f in SOURCES}


def verify(runtime, result):
    count, rounds = (4, 12) if runtime == "csharp" else (5, 10)
    keys = [(size, order, shape) for size in SIZES for order in ("sorted", "shuffled", "rebuilt")
            for shape in ("numbers", "invoices") if shape == "invoices" or order != "rebuilt"]
    if len(result["cases"]) != len(keys) or len(result["methods"]) != count:
        raise ValueError("Incomplete matrix")
    for row, key in zip(result["cases"], keys):
        size = key[0]
        expected = sum(1 + i * 1000 // size for i in range(size // 2, size))
        repeats = 1000000 // size
        if (row["size"], row["order"], row["shape"]) != key or (row["expected"], row["repeats"]) != (expected, repeats):
            raise ValueError(f"Unexpected input or total for {key}")
        if [(s["round"], s["index"]) for s in row["samples"]] != [
                (r, (r + k) % count) for r in range(rounds) for k in range(count)]:
            raise ValueError(f"Missing sample or unexpected method order for {key}")
        for sample in row["samples"]:
            if sample["check"] != expected * repeats or not (0 < sample["ns"] < float("inf")):
                raise ValueError(f"Incorrect timed result for {key}")


def summary(runs, field="ns"):
    for i, row in enumerate(runs[0]["cases"]):
        values = [median(median(s[field] for s in run["cases"][i]["samples"] if s["index"] == j)
                         for run in runs) for j in range(len(runs[0]["methods"]))]
        yield row, values


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path("local/results.json"))
    output = parser.parse_args().output
    if output.exists():
        parser.error("Choose a new results path")
    output.parent.mkdir(exist_ok=True, parents=True)
    subprocess.run(["dotnet", "build", "csharp", "-c", "Release", "--nologo"], cwd=ROOT, check=True)
    commands = {"csharp": ["dotnet", "csharp/bin/Release/net10.0/RecordLoops.dll"],
                "node": ["node", "node/benchmark.mjs"]}
    data = {"utc": dt.datetime.now(dt.timezone.utc).isoformat(), "os": platform.system(),
            "release": platform.release(), "architecture": platform.machine(), "logical_cpus": os.cpu_count(),
            "sdk": run("dotnet", "--version").strip(), "sha256": hashes(), "csharp": [], "node": []}
    for trial in range(3):
        for name in (["csharp", "node"] if trial % 2 == 0 else ["node", "csharp"]):
            result = json.loads(run(*commands[name]))
            verify(name, result)
            data[name].append(result)
            print(name, trial + 1, "verified", flush=True)
    if hashes() != data["sha256"]:
        raise ValueError("Sources changed during measurement")
    with output.open("x", encoding="utf-8") as stream:
        json.dump(data, stream, indent=1)
        stream.write("\n")
    for name in commands:
        print(name, "milliseconds per million visits", *data[name][0]["methods"])
        for row, values in summary(data[name]):
            print(row["size"], row["shape"], row["order"], *(f"{v/1e6:.3f}" for v in values))


if __name__ == "__main__":
    main()
