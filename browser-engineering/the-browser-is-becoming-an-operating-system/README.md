# The Browser Is Becoming an Operating System: the example

The laboratories and the measurement bench behind the pH7x article *The Browser Is Becoming an
Operating System*. They measure what a browser tab can do that used to need a native program:
keep the interface responsive while it computes, run WebAssembly with SIMD and threads, compute
on the GPU with WebGPU, keep a SQLite database in the origin private file system, process an
image across workers and keep working offline with a service worker. A capability inspector
reports which of those the browser offers, by trying each one.

The article quotes this code by region (`// #region name` ... `// #endregion`); every quoted
block is the region as it stands here. The site renders its own interface around these modules;
the computation, the workers, the WebAssembly, the shader and the service worker are the files
below. Each laboratory runs on a page of its own in the site's
[Engineering Labs](https://ph7x.com/labs/), in the reader's browser.

Nothing here sends data anywhere. The bench posts its report to the server it was loaded from,
on 127.0.0.1, and that server writes it to `results/raw/`. No laboratory reads the user agent
string, and the capability inspector returns plain data to its caller.

## Prerequisites

- Node.js 22.12 or newer, for the tests, the WebAssembly build, the summary and the bench server.
- For the bench in real browsers, any of: Google Chrome, Firefox, or Playwright's WebKit build
  (installed separately, see *Run*). None is needed for the tests.
- Nothing else: no bundler, no cloud account, no credential.

## Versions

| Package | Version | Used by |
| --- | --- | --- |
| `@sqlite.org/sqlite-wasm` | 3.55.0-build1 | the SQLite worker, the tests |
| `wabt` | 1.0.39 | building `src/wasm/*.wasm` from the `.wat` text (development only) |

`package-lock.json` pins every transitive package. The browsers measured on 22 December 2026
were Google Chrome 159.0.8154.112, Mozilla Firefox 162.0.1 and Playwright's WebKit build 27.2;
the tests were run with Node.js 22.23.5 and 26.15.1.

## Project layout

| Path | What it holds |
| --- | --- |
| `src/kernels/` | prime counting and the image kernels in JavaScript, the reference for every other implementation |
| `src/wasm/` | the WebAssembly text (`kernels.wat`, `threads.wat`), the built modules, the loader and the feature modules |
| `src/gpu/blur.js` | the WebGPU blur: adapter, device, WGSL shader, timed phases |
| `src/workers/` | the dedicated workers: compute, image strips, shared memory, SQLite, capability checks |
| `src/lab/` | the logic of each laboratory, free of any interface: responsiveness, the audit log, the notebook, parallel image strips, shared primes |
| `src/offline/sw.js` | the offline notebook's service worker, confined to its folder; it keeps only what the page names, fetched without the reader's cookies, and never a response marked `no-store` or `private` |
| `src/capabilities.js` | the capability inspector |
| `bench/` | the bench page, its static server and the script that runs it in each browser |
| `tools/` | the WebAssembly build and the summary of the raw reports |
| `results/` | every raw report, `summary.json` and `SHA256SUMS` |
| `test/` | the `node:test` suite |

## Install

```bash
npm ci
```

## Configuration

There is nothing to configure for the tests or for a local run. The bench server takes
`--port` (8787 by default) and `--host` (127.0.0.1 by default). It serves every file twice:
under `/` as most of the web serves it, and under `/isolated/` with
`Cross-Origin-Opener-Policy: same-origin` and `Cross-Origin-Embedder-Policy: require-corp`,
which make the page cross-origin isolated so that `SharedArrayBuffer` and shared WebAssembly
memory exist. 127.0.0.1 is a secure context, so WebGPU, OPFS and service workers are available
without a certificate.

`bench/run.mjs` takes `--browser chrome|firefox|webkit`, `--runs` (3), `--samples` (5),
`--suites` (all), `--modes ordinary,isolated`, `--webgpu-flag` for Chrome, and the paths
`--chrome`, `--firefox`, `--webkit` and `--playwright` when the defaults are not on the `PATH`.

## Build

```bash
npm run build:wasm
```

This assembles `src/wasm/kernels.wat` and `src/wasm/threads.wat` with `wabt` and writes the
feature modules the capability inspector validates. The built files are committed, and
`npm run check:wasm` fails if they differ from a fresh build.

## Run

Serve the bench and open it in any browser on the same machine:

```bash
npm run serve
```

Then open `http://127.0.0.1:8787/bench/` for the ordinary page, and
`http://127.0.0.1:8787/isolated/bench/` for the shared-memory suite. Choose the suites and the
number of samples, and the page shows its report and offers it as a JSON file. Nothing runs until
you press the button.

To run the bench as the article's campaign did, in a fresh profile per launch, with the report
written to `results/raw/<date>/`:

```bash
npm run bench -- --browser chrome --runs 3
npm run bench -- --browser chrome --runs 3 --webgpu-flag
npm run bench -- --browser firefox --runs 3
npm run bench -- --browser webkit --runs 3 --playwright <folder>/node_modules/playwright
```

Chrome and Firefox are started as ordinary processes with no automation protocol. WebKit has no
installed browser on Linux, so it is Playwright's build, driven by Playwright: install it in a
folder of your own with `npm install playwright` and `npx playwright install webkit`, and pass
that folder. Then summarize every report of a day:

```bash
node tools/summarize.mjs results/raw/<date>
```

The summary pools every sample of every launch, keeps the median, the minimum, the maximum, the
count and each launch's own median, and refuses to summarize a blur whose bytes differ between
engines or browsers, or a prime count that is not the published one.

## Test

```bash
npm test
```

This checks the built WebAssembly against a fresh build, recomputes the summary and
`SHA256SUMS` from the raw reports and compares them with the committed files, then runs 68
`node:test` tests:

- 13 on the kernels: JavaScript trial division against a sieve and the published counts,
  WebAssembly against JavaScript, the blur in JavaScript, scalar WebAssembly and SIMD
  WebAssembly producing identical bytes, filters by strips equal to filters on the whole image,
  transforms as permutations, and every feature module valid for the engine running the tests;
- 8 on the audit log, against the real SQLite WebAssembly build in Node.js: rows, inserts, the
  insert limits, the fixed queries, the bound identifier, the plan change an index makes, and an
  export that reopens with the same rows;
- 1 on the SQLite worker: a pool another tab holds, which this tab cannot open, is left as it
  is, and the library installed reads the option that says so;
- 3 on WebAssembly threads in Node.js workers over one shared memory;
- 28 on the offline notebook: the files it keeps are the page and what the page rendered,
  never what its scripts fetched, and a page can leave out a file it must not hold, such as
  a signed-in reader's picture; reading the notes, or deleting one, never creates their
  database, whether the browser lists its databases or the notebook has to open one to ask,
  and a browser that refuses is reported rather than read as no notes; a note is deleted only
  if it is still the one shown, so a note another tab saved under the same number after
  removing the notebook stays; every connection lets go when another tab deletes the database;
  what the cache holds is counted without opening it; removing everything asks for one
  deletion, deletes every cache the notebook made and no other, a cache a worker makes while
  it activates included, and says whether the database was deleted, never there, waiting for
  another tab to let go of it, which a deletion queued behind another tab's is too, or failed,
  the worker and the cache removed even then; a later version's cache is left alone; a worker
  that fails to install is reported rather than waited for;
- 13 on the notebook's service worker, run in Node.js against a cache and a network of their
  own: it keeps what the page names, fetched without the reader's cookies, and never a file
  its server marks `no-store` or `private`; answering a request never writes its cache, and
  counting what it keeps opens none, so a cache the page removed is not made again; offline
  it answers from what it kept; a second keep replaces the first; activating carries an older
  version's files, without what this version never keeps, then deletes that version's cache
  and touches no other, a later version's included; and a cache the older worker writes again
  while it finishes a request is deleted by the next request, or, after the last one, once
  that worker has given up on every request it was answering;
- 2 on the capability inspector: a storage amount is written in the unit it is counted in, and
  so is what the storage check reports.

The tests prove that the code computes what it should. They prove nothing about how fast a
browser runs it, which is what the bench measures.

## Deploy

Deployment was **not executed** from this folder. The site that carries the article builds its
own interface around these modules and serves them as static files. Any static host can serve
them, with four conditions:

- `.wasm` files must be served as `application/wasm`, or `WebAssembly.compileStreaming` fails
  and the loader falls back to compiling the bytes.
- Only the page that needs shared memory, and its worker scripts, should carry
  `Cross-Origin-Opener-Policy: same-origin` and `Cross-Origin-Embedder-Policy: require-corp`.
  Isolation stops cross-origin resources that do not opt in from loading and cuts the page off
  from popup windows, which breaks popup sign-in.
- The service worker must be registered with the scope of the notebook's own folder, and served
  from that folder. It never keeps a response marked `Cache-Control: no-store` or `private`,
  and fetches what it keeps without the reader's cookies, so an answer that names its reader,
  such as a session check's, must carry one of those, as it should for any cache.
- A content security policy that restricts scripts must allow `'wasm-unsafe-eval'` and the
  workers' origin in `worker-src`.

## Method

The campaign ran on one machine: an AMD Ryzen 7 160 with 8 cores, 16 logical processors, an
integrated RDNA 2 GPU and 22 GiB of memory, Ubuntu 26.04.1 LTS on kernel 7.0.0-48, on mains
power, governor `powersave`, energy preference `balance_performance`. Each browser was launched
three times with a new, empty profile, once for the ordinary page and once for the isolated one.
Every measurement ran a warm-up first (two for the JavaScript blur), then five samples, or three
for the longest suites; a message round trip discarded its first two. Every report records the
machine, the load average, the browser version and its flags.

The test image is synthetic and deterministic, and the audit log is generated from a seed, so
every browser received the same input and every result can be compared byte for byte.

## Results

Medians from `results/summary.json`, in milliseconds.

| Measurement | Chrome | Firefox | WebKit |
| --- | --- | --- | --- |
| Primes below 5 million, longest gap between frames, one task on the main thread | 439 | 491 | 435 |
| The same, in a dedicated worker | 17.3 | 18 | 17 |
| 64 MiB to a worker and back, copied | 169.9 | 148 | 43 |
| 64 MiB to a worker and back, transferred | 0 | 0 | 0 |
| Primes below 10 million, JavaScript | 1,157.9 | 1,295 | 1,150 |
| Primes below 10 million, WebAssembly | 1,142.7 | 1,186 | 1,146 |
| Blur, 2048 × 2048, one pass, JavaScript | 347.6 | 355 | 225 |
| Blur, 2048 × 2048, one pass, WebAssembly SIMD | 32.5 | 36 | 30 |
| 100,000 rows inserted into SQLite on OPFS | 913.6 | 640 | 597 |
| Image chain, 2048 × 2048, one worker to eight | 580.7 to 125.2 | 795 to 204 | 550 to 137 |
| Shared-memory primes, one thread to eight | 1,157 to 189 | 1,254 to 227 | 1,156 to 183 |

WebGPU ran only in Chrome started with `--enable-unsafe-webgpu` and Vulkan enabled: ten blur
passes over 1024 × 1024 took 22.6 ms against 55.9 ms for WebAssembly SIMD, and one pass over
512 × 512 took 10.3 ms against 1.9 ms. Firefox and Playwright's WebKit on Linux had no
`navigator.gpu`.

## Limitations

- One machine. Windows, macOS, Safari itself and every mobile engine were not measured.
- Headless browsers. Chrome and Firefox ran headless; frame timing in a visible window, with a
  real display, can differ.
- Playwright's WebKit is not Safari: it is built from the WebKit main branch, around a different
  browser. It reported 8 logical processors on a machine with 16, so the shared-memory suite did
  not ask it for more.
- WebGPU needed a flag on this Linux machine, so its numbers describe a configuration a visitor
  would not have by default.
- Timers are coarsened. On the ordinary page Firefox and WebKit returned whole milliseconds, so
  their results of a few milliseconds are counts of ticks.
- The CPU governor was `powersave`. Absolute times depend on it; comparisons within one run of
  one browser do not.
- The offline notebook is part of the site, not of this folder: its service worker is
  `src/offline/sw.js`, and its page was validated on the site in Chrome, Firefox and WebKit.
- The capability inspector reports what one page in one browser offered at one moment. A
  permission-gated interface is reported as present, never requested.

## References

Checked on 22 December 2026.

- [WHATWG HTML: Web workers](https://html.spec.whatwg.org/multipage/workers.html)
- [WHATWG HTML: Timers](https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html)
- [WHATWG HTML: Safe passing of structured data](https://html.spec.whatwg.org/multipage/structured-data.html)
- [WICG: Prioritized Task Scheduling](https://wicg.github.io/scheduling-apis/)
- [W3C: High Resolution Time](https://w3c.github.io/hr-time/)
- [WebAssembly Core Specification](https://webassembly.github.io/spec/core/)
- [WebAssembly Web API](https://webassembly.github.io/spec/web-api/)
- [WebAssembly threads proposal](https://github.com/WebAssembly/threads)
- [W3C: WebGPU](https://www.w3.org/TR/webgpu/)
- [W3C: WebGPU Shading Language](https://www.w3.org/TR/WGSL/)
- [WHATWG: Storage Standard](https://storage.spec.whatwg.org/)
- [WHATWG: File System Standard](https://fs.spec.whatwg.org/)
- [SQLite: Persistent storage options for WebAssembly](https://sqlite.org/wasm/doc/trunk/persistence.md)
- [W3C: Service Workers](https://www.w3.org/TR/service-workers/)
- [MDN: SharedArrayBuffer and its security requirements](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/SharedArrayBuffer)
- [web.dev: A guide to enable cross-origin isolation](https://web.dev/articles/cross-origin-isolation-guide)
- [Playwright: Browsers](https://playwright.dev/docs/browsers)

## Licence

MIT. See `LICENSE`.
