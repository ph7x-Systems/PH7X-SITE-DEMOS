# A million visits in C# and Node.js

Sum invoice amounts strictly above 500 cents. Compare ascending values, shuffled references and fresh
objects constructed in the same shuffled order. The rebuild happens outside the timer. The number
arrays provide a control with no nested invoice objects. All inputs are synthetic.

## Reproduce

Use Python 3.9 or later, Node.js 22 and a .NET 10 SDK with a .NET 10 runtime. Use the versions below
for the closest comparison. The programs need no credentials, third-party packages or services.
From this directory, choose a new output file. The driver refuses to overwrite an existing one.

~~~sh
python3 -I -B measure.py --output local/results.json
~~~

On Windows with the Python launcher, run this from PowerShell.

~~~powershell
py -3 -I -B measure.py --output local/windows.json
~~~

For a quick correctness check without benchmarking, run these commands.

~~~sh
dotnet build csharp -c Release
dotnet csharp/bin/Release/net10.0/RecordLoops.dll --check
node node/benchmark.mjs --check
~~~

The driver builds in Release, alternates the order of the two runtimes over three pairs of sequential
processes and checks every recorded sum in Python. Each size uses 1 + floor(1000 × index / size) cents.
Both implementations use the same Fisher-Yates shuffle with seed 42. Every measured batch visits one
million source entries including repeats. Extra work such as filtering and reducing is part of the time.
Methods rotate through every starting position. C# uses four warm-up rounds and twelve measured rounds.
Node.js uses five and ten. Each printed value is the median of three process medians, in milliseconds.

In each sample, ns is elapsed time for the whole batch. In C#, allocated counts managed bytes on the
current thread and collections counts changes in the generation zero collection counter. In Node.js,
heapDelta is the signed change in heapUsed and collections counts observed GC events starting in the
timed interval. The heap can shrink across a batch. Neither counter describes peak process memory.

## Evidence and diagnostics

The linux directory contains results from Ubuntu 26.04.1 LTS on AMD Ryzen 7 160 with Radeon Graphics,
x64. The macos directory contains the repeat on an Apple M4 running macOS 27.2.1 (26B131), native
arm64. Both used Node.js 22.23.5 and .NET 10.0.16 with SDK 10.0.405. Each results.json contains all
timed samples, the five source digests and runtime versions. Each manifest.json records the host,
one-minute load averages before and after the run, diagnostic times and hashes of the three files.
We ran one process at a time on shared machines without core pinning. The article reports the
minimum and maximum of the three process medians as the range for each indexed invoice scan.
The timed runs used default JIT settings. To inspect generated code separately after the build, use
a new directory. The last line of the Node.js output contains diagnostic-run results and is discarded.

~~~sh
mkdir -p local/jit
DOTNET_JitDisasm='Loops:Indexed Loops:Each Loops:SpanLoop' DOTNET_JitStdOutFile=local/jit/dotnet.txt dotnet csharp/bin/Release/net10.0/RecordLoops.dll > /dev/null
node --print-opt-code --print-opt-code-filter=indexedInvoices node/benchmark.mjs | sed '/^{"runtime":/,$d' > local/jit/node.txt
~~~

On another machine, share the three invoice rows at one million, the OS, CPU, architecture and runtime
versions in the article comments. Leave out paths and personal details. Nothing is posted automatically.
