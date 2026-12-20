"""Derive each row directly from one complete trial. Only standard Python is needed."""
import csv
import hashlib
import json
import math
from collections import Counter
from pathlib import Path
from statistics import mean

BASE = Path(__file__).resolve().parents[1]
DESIGN = json.loads((BASE / "experiments/design.json").read_text())
FOLLOW = ("steady", "retry", "rescue", "once", "bounded", "controlled", "breaker", "large")


def trials(root):
    for series, names in [("raw", DESIGN["cases"]), ("follow", FOLLOW)]:
        folder = root / series
        info = json.loads((folder / "machine.json").read_text())
        for source, digest in info["sources"].items():
            if hashlib.sha256((BASE / source).read_bytes()).hexdigest() != digest:
                raise ValueError(f"Different capture source: {source}")
        files = {f"{i}-{name}.json" for name in names for i in range(1, DESIGN["blocks"] + 1)}
        if {p.name for p in folder.glob("*-*.json")} != files:
            raise ValueError(f"Incomplete or unexpected trials in {series}")
        for filename in sorted(files):
            trial = json.loads((folder / filename).read_text())
            name = trial["case"]
            expected = DESIGN["default"] | DESIGN["cases"][name]
            if series == "follow":
                expected["timeout"] = 120
            assert expected == trial["policy"]
            assert filename == f'{trial["block"]}-{name}.json'
            yield series, trial


def rank(values, p):
    return sorted(values)[math.ceil(len(values)*p)-1]


def reduce_trial(series, d):
    r, a, samples = d["requests"], d["attempts"], d["readings"]
    cfg = d["policy"]
    info = dict(series=series, case=d["case"], block=d["block"])
    seconds = cfg["seconds"]
    paced = cfg["mode"] == "paced"
    assert not paced or len(r) == cfg["rate"] * seconds
    assert {q[0] for q in r} == set(range(1, len(r)+1))
    assert samples[-1][1:3] == [0, 0]
    assert all(0 <= s[3] <= cfg["pool"] for s in samples)
    counts = Counter(x[0] for x in a)
    assert all(1 <= i <= len(r) and n <= cfg["tries"] for i, n in counts.items())
    winners = {(q[0], counts[q[0]]) for q in r if q[3] == "ok" and q[4] in ("miss", "off")}
    assert winners <= {(x[0], x[1]) for x in a if x[9]}
    for x in a:
        assert x[2] <= x[3] <= x[7] and x[8] >= 0
        assert x[4] == (100 if cfg["fault"] and 2000 <= x[3] < 3000 else 25) or (
            x[4] == 0 and x[3]-x[2] >= cfg["timeout"] and (cfg["expire"] or cfg["rescue"]))
    waste = sum(x[6] for x in a if (x[0], x[1]) not in winners)
    hist = Counter(q[3] for q in r)
    assert set(hist) <= {"timeout","ok","open","shed"}
    hit = Counter(q[4] for q in r)
    rows = []
    for t in range(seconds):
        cohort = [q for q in r if t <= q[5]/1000 < t+1]
        lat = [q[7]-q[6] for q in cohort]
        obs = [s for s in samples if t <= s[0]/1000 < t+1]
        outcome = Counter(q[3] for q in cohort)
        issued = [x for x in a if t <= x[2]/1000 < t+1]
        rows.append(dict(**info, second=t, n=len(lat), good=outcome["ok"],
                         timeout=outcome["timeout"], rejected=outcome["open"]+outcome["shed"],
                         issued=len(issued), retries=sum(x[1]>1 for x in issued),
                         completed=sum(t <= x[7]/1000 < t+1 for x in a),
                         ready=mean(s[2] for s in obs), active=mean(s[3] for s in obs),
                         full=sum(s[3]==cfg["pool"] for s in obs)/len(obs), probes=len(obs),
                         p50=rank(lat,.5), p95=rank(lat,.95), p99=rank(lat,.99), p999=rank(lat,.999)))
    ok = [row["good"] for row in rows]
    recovery = next((t-3 for t in range(3,seconds-1) if min(ok[t:t+2])>=81), None)
    if not paced or not cfg["fault"]:
        recovery = None
    sec = max(seconds, max(q[7] for q in r)/1000)
    # Count both sides on the same monotonic clock, including partial work at t=3.
    before = lambda ms: sum(x[2] < ms <= x[7] for x in a)
    sent = sum(3000 <= x[2] < 7000 for x in a) if paced else 0
    finished = sum(3000 <= x[7] < 7000 for x in a) if paced else 0
    if paced:
        assert before(3000) + sent - finished == before(7000)
    summary = dict(**info, n=len(r), good=hist["ok"], timeout=hist["timeout"], shed=hist["shed"],
                   opened=hist["open"], attempts=len(a), retries=len(a)-len(counts),
                   discarded=sum(not x[4] for x in a), sql=sum(bool(x[4]) for x in a),
                   winners=len(winners), wasted_s=waste/1000, amplification=len(a)/len(r),
                   hits=hit["hit"], misses=hit["miss"]+hit["join"], joined=hit["join"],
                   recovery_s=recovery, drain_s=max(0,max(x[7] for x in a)/1000-seconds),
                   late_start_ms=max(q[6]-q[5] for q in r), pre=sum(ok[:2]), final=ok[-1],
                   peak_ready=max(s[2] for s in samples), pool_wait_ms=mean(x[5] for x in a if x[4]),
                   throughput=len(r)/sec, goodput=hist["ok"]/sec,
                   post_pulse=sum(ok[3:]), observations=len(samples), pending_3=before(3000) if paced else None,
                   sent_3_to_7=sent if paced else None, finished_3_to_7=finished if paced else None,
                   pending_7=before(7000) if paced else None,
                   slow_deliveries=sum(x[4] == 100 for x in a))
    resources = []
    for key in samples[0][4]:
        values = [s[4][key] for s in samples]
        resources.append(dict(**info, service=key,
                              cores=(values[-1][0]-values[0][0])*1000/(samples[-1][0]-samples[0][0]),
                              peak_mib=max(v[1] for v in values)/2**20))
    return summary, rows, resources


def tables(root):
    totals, seconds, resources, data = [], [], [], {}
    for series, trial in trials(root):
        total, bins, usage = reduce_trial(series, trial)
        totals.append(total)
        seconds.extend(bins)
        resources.extend(usage)
        data[series, trial["case"], trial["block"]] = trial
    return totals, seconds, resources, data


def write(root, dest):
    dest.mkdir(exist_ok=True, parents=True)
    for name, rows in zip(("trials", "seconds", "resources"), tables(root)[:3]):
        with (dest / (name+".csv")).open("w", newline="") as f:
            writer = csv.DictWriter(f, fieldnames=rows[0], lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows)


if __name__ == "__main__":
    import sys
    write(Path(sys.argv[1]), Path(sys.argv[2]))
