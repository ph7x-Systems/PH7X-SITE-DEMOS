"""Verify the frozen evidence and regenerate every table and figure off-line."""
import csv
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

base = Path(__file__).resolve().parents[1]
results = base / "results"


def verify():
    hashes = {line.split("  ")[1]:line.split("  ")[0] for line in
              (results / "figure-hashes.txt").read_text().splitlines()}
    assert len(hashes) == 15
    for record in (results / "SHA256SUMS").read_text().splitlines():
        digest, name = record.split("  ")
        assert hashlib.sha256((base / name).read_bytes()).hexdigest() == digest, name
    with tempfile.TemporaryDirectory() as out:
        for folder, script in [("tables","reduce"), ("figures","figures")]:
            rebuilt = Path(out) / folder
            subprocess.run([sys.executable, "-B", str(base / "analysis" / (script+".py")),
                            str(results), str(rebuilt)], check=True)
            if folder == "tables":
                assert sorted(p.name for p in rebuilt.iterdir()) == sorted(p.name for p in (results / folder).iterdir())
                for p in rebuilt.iterdir():
                    assert p.read_bytes() == (results / folder / p.name).read_bytes(), p.name
            else:
                assert set(hashes) == {p.name for p in rebuilt.iterdir()}
                for p in rebuilt.iterdir():
                    assert hashlib.sha256(p.read_bytes()).hexdigest() == hashes[p.name], p.name
                    root = ET.parse(p).getroot()
                    assert root.find("{http://www.w3.org/2000/svg}desc") is not None
    with (results / "tables/trials.csv").open() as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == 72
    for r in rows:
        assert sum(int(r[k]) for k in ("good","timeout","shed","opened")) == int(r["n"])
        assert int(r["sql"]) + int(r["discarded"]) == int(r["attempts"])
        assert int(r["winners"]) <= int(r["sql"])
    print("Verified", len(rows), "trials,", sum(int(r["n"]) for r in rows), "requests and all figures.")


if __name__ == "__main__":
    verify()
