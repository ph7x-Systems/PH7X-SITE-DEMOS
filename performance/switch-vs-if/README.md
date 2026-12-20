# Switch versus if/else in Node.js and C#

Eight exact matches return 1 through 8 in order. The default returns 0. Both dependency-free programs compare the two implementations on all nine paths before timing. Each then checks the sum for every warm-up and timed trial. The driver checks the six workload checksums across three fresh processes per runtime.

## Run locally

Use Python 3.9 or later, Node.js 22.23.5 (V8 12.4.254.21-node.57) and the .NET 11.0.101 SDK with runtime 11.0.1 to match the captures. From this directory run the following command with a new output path.

```sh
python3 -I -B measure.py --output local/results.json
```

The driver builds the optimized net11.0 project in Release with package sources disabled. It creates the parent directory and refuses to replace an existing file. The default destination is `local/results.json`. The Linux capture used `--output linux/results.json`. For a single process use `node node/benchmark.mjs` or, after the build, `dotnet csharp/bin/Release/net11.0/SwitchVsIf.dll`.

Each process runs mixed, hot first and hot last integers, then the same distributions with reused string literals. See `disassembly/manifest.json` for the shared counts. Mixed is nonuniform. The hot populations contain only the hot case, cases 4 to 6 and the default. Each trial cycles through the same 65,536 inputs 64 times for 4,194,304 lookups. Each workload warms both forms three times and alternates their order over nine measured rounds, starting with if/else.

The JSON retains each process's median, minimum and maximum in ns per lookup for each form. The article takes the median of the three process medians. Indexing, calls where retained, returns and accumulation are included. Keep the machine quiet and repeat with representative values before changing application code.

## Try the same workloads on Windows

Windows has no retained measurement here. With the Python launcher, Node.js and the .NET SDK on PATH, try this command from PowerShell in the extracted directory.

```powershell
py -3 -I -B measure.py --output local/windows.json
```

After the checksum check passes, you can share the printed medians in the article comments with the Windows version, processor, architecture and runtime versions. Omit local paths and identifying details. Nothing is submitted automatically.

## Evidence from 20 December 2026

- `results.json` and `disassembly/` hold the original macOS 27.2.1 (26B131) capture on Apple M4, ARM64, 10 logical CPUs and 24 GiB RAM.
- `linux/results.json`, `linux/node-x64.txt`, `linux/dotnet-x64.txt` and `linux/manifest.json` hold the Ubuntu 26.04.1 LTS capture on AMD Ryzen 7 160 with Radeon Graphics, x64, 16 logical CPUs and 23,240,260 KiB reported by MemTotal. The manifest records kernel, resource limits, load and SHA-256 hashes.

Both used the versions above with default tiering and no core pinning or exclusive access. CPU, architecture and OS changed together. Neither run measures an isolated OS effect, Windows, freshly parsed strings or a service.

## Inspect generated code separately

After the build, use a fresh directory for each diagnostic capture. On Linux the .NET filter also includes the calling loops.

```sh
mkdir local/jit
node --print-opt-code --print-opt-code-filter='*' node/benchmark.mjs > local/jit/node-x64.txt
DOTNET_JitDisasm='*IfNumber* *SwitchNumber* *IfString* *SwitchString* *Measure*' DOTNET_JitStdOutFile=local/jit/dotnet-x64.txt dotnet csharp/bin/Release/net11.0/SwitchVsIf.dll
```

For the Mac capture use these commands in a fresh extraction after the build.

```sh
mkdir local/jit
node --print-opt-code --print-opt-code-filter='*' node/benchmark.mjs > local/jit/node-arm64.txt
DOTNET_JitDisasm='*IfNumber* *SwitchNumber* *IfString* *SwitchString*' DOTNET_JitStdOutFile=local/jit/dotnet-arm64.txt dotnet csharp/bin/Release/net11.0/SwitchVsIf.dll
```

Read the TurboFan functions and the optimized Tier1 listings. The Node string dispatch instructions match within each capture at offsets 0x54 through 0xb0 on ARM64 and 0x48 through 0xda on x64. Addresses, inlining, compilation order and profiles can change. Discard all diagnostic timings.
