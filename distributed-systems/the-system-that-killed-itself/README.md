# The System That Killed Itself

Can one second of slow reads prevent fresh clients from getting an answer after
normal service time returns? This is a local synthetic price service and the
complete capture behind the pH7x experiment. It does not need any cloud account.

## Inspect without starting services

Use Python 3.12 from this directory. The analysis uses only its standard library.

~~~sh
python3 -B tests/check.py
python3 -B analysis/reduce.py results local/tables
python3 -B analysis/figures.py results local/plots aftermath
python3 -B analysis/figures.py results local/all
~~~

For one plot, supply its filename stem as above. Every plot reads the original
records. It does not require the CSV or any other plot. The script checks the
complete input set so a missing trial cannot silently improve a chart.
Open [the plots](results/figures/), [per-trial values](results/tables/trials.csv),
[one-second series](results/tables/seconds.csv) and [resource data](results/tables/resources.csv).
The SVG description embeds the effective configurations, sample sizes and machine record.
Use the CSV for individual values when marks overlap. The figure sources retain floating
point precision before drawing. Lines only connect observations. No smoothing or fitted model.

## Reproduce the load

Use an isolated Linux development host with local Docker Engine, Compose v2 or newer,
readable cgroup v2 counters and process statistics, Node.js 22.23.5, .NET SDK 10.0.405
with ASP.NET Core 10.0.16 and Python 3.12 with venv. The measured system is described in
[the first manifest](results/raw/machine.json) and [the follow-up](results/follow/machine.json).
Use the local Docker socket. Ports 51436, 51437, 55436, 56386 and 55676 must be free.
The two services and the published container ports bind to loopback. Run on a trusted
machine without other workloads. Package restores and image pulls require network access.
No token or existing database is needed. The driver creates a disposable Compose project,
generates its own access key, stops its children and removes its own volumes on exit.

~~~sh
python3 -m venv local/env
local/env/bin/python -m pip install -r requirements.txt
npm ci --prefix src --ignore-scripts --no-audit --no-fund
dotnet restore src/Quotes.csproj --locked-mode --configfile src/NuGet.Config
dotnet build src -c Release --no-restore
local/env/bin/python -B measure.py local/new/raw
local/env/bin/python -B sensitivity.py local/new/follow
python3 -B analysis/reduce.py local/new local/new/tables
python3 -B analysis/figures.py local/new local/new/figures
~~~

Supply fresh capture directories each time. Do not overwrite the published data.
Expect different timings. Report all blocks, software and load, including the
steady control, when challenging the interpretation. The fixed decision rule
is in [the protocol](experiments/protocol.md). A workload slow enough to exceed
the 45 second safety stop needs a separate design. Never splice incomplete trials.

## What each comparison changes

| Question | Cases | Read first |
|---|---|---|
| 01 Capacity and 08 concurrency | users2, users4, users8, users16 | [Clients](results/figures/clients.svg) |
| 02 Retry feedback | steady, once, retry | [Balance](results/figures/balance.svg) |
| 03 Timeout | retry, long and the follow-up | [Budget](results/figures/budget.svg) |
| 04 Cold cache | stampede, shared | [Refills](results/figures/cache.svg) |
| 05 Breaker | breaker, retry, bounded | [Admission](results/figures/admission.svg) |
| 06 Queue | retry through drain | [Drain](results/figures/drain.svg) |
| 07 Pool | small, retry, large | [Slots](results/figures/pools.svg) |
| 09 Persistence | steady, retry, rescue, once | [Aftermath](results/figures/aftermath.svg) |
| 10 Policy | controlled, bounded, once, retry | [Cost](results/figures/cost.svg) |

[Design](experiments/design.json) · [Workloads](workloads/) · [Pulse and policies](fault-injection/) · [Array dictionary](telemetry/)

The first 55 ms rescue trial failed before injection. That observation motivated
a separate 120 ms sensitivity series in sensitivity.py. It repeats eight cases,
three blocks each, retaining the entire original series. Comparisons across sessions
are exploratory. The 180 ms case lacks a matched no-pulse control.
Three blocks on a single shared host do not support population confidence claims.
The observations cannot establish an asymptotic threshold or compare language speed.
The source is covered by the repository MIT licence. Dependencies retain their own licences.
