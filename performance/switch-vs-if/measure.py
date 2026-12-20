#!/usr/bin/env python3
"""Capture three fresh-process Node.js and C# runs and verify their checksums."""
import argparse
import hashlib
import json
from pathlib import Path
import platform
import statistics
import subprocess
from datetime import datetime, timezone

ROOT = Path(__file__).resolve().parent
NODE = ROOT / "node" / "benchmark.mjs"
PROJECT = ROOT / "csharp" / "SwitchVsIf.csproj"
CS = ROOT / "csharp" / "Program.cs"
DLL = ROOT / "csharp" / "bin" / "Release" / "net11.0" / "SwitchVsIf.dll"


def run(command):
    return json.loads(subprocess.check_output(command, cwd=ROOT, text=True))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path("local/results.json"),
                        help="New results file relative to the example directory")
    target = ROOT / parser.parse_args().output
    if target.exists():
        parser.error(f"Refusing to overwrite {target}. Choose a new --output path.")
    target.parent.mkdir(parents=True, exist_ok=True)

    subprocess.run(["dotnet", "build", str(PROJECT), "-c", "Release", "--nologo"],
                   cwd=ROOT, check=True, stdout=subprocess.DEVNULL)
    node = [run(["node", str(NODE)]) for _ in range(3)]
    csharp = [run(["dotnet", str(DLL)]) for _ in range(3)]
    names = [entry["workload"] for entry in node[0]["results"]]
    if len(set(names)) != 6 or not all(
        [entry["workload"] for entry in item["results"]] == names
        for item in node + csharp
    ):
        raise ValueError("Expected the same six workloads in every process")
    for i in range(len(names)):
        if len({item["results"][i]["checksum"] for item in node + csharp}) != 1:
            raise ValueError(f"Checksum mismatch for {names[i]}")

    def summary(runs):
        return [{"workload": name,
                 "if_ns_per_lookup": statistics.median(r["results"][i]["if_ns_per_lookup"] for r in runs),
                 "switch_ns_per_lookup": statistics.median(r["results"][i]["switch_ns_per_lookup"] for r in runs)}
                for i, name in enumerate(names)]

    result = {
        "captured_at_utc": datetime.now(timezone.utc).isoformat(),
        "cpu": subprocess.check_output(["sysctl", "-n", "machdep.cpu.brand_string"], text=True).strip()
        if platform.system() == "Darwin" else node[0]["cpu"],
        "source_sha256": {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                          for path in (NODE, PROJECT, CS)},
        "method": "Nine timed rounds per process; medians of nine, then medians of three fresh processes.",
        "node": {"summary": summary(node), "runs": node},
        "csharp": {"summary": summary(csharp), "runs": csharp},
    }
    with target.open("x", encoding="utf-8") as output:
        json.dump(result, output, indent=2)
        output.write("\n")
    print(f"PASS: six workloads; both implementations and runtimes have matching checksums. {target}")
    for runtime in ("node", "csharp"):
        print(runtime)
        for entry in result[runtime]["summary"]:
            print(f"  {entry['workload']}: if {entry['if_ns_per_lookup']:.2f}, switch {entry['switch_ns_per_lookup']:.2f} ns/lookup")


if __name__ == "__main__":
    main()
