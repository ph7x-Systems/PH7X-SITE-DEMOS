/**
 * Summarize the raw bench reports into results/summary.json.
 *
 *   node tools/summarize.mjs [results/raw/<date>] [--check]
 *
 * Statistics: for each measurement, every sample of every launch is pooled;
 * the summary keeps the median, the minimum, the maximum and the count, plus
 * the median of each launch, so the spread between launches stays visible.
 * Nothing is averaged across browsers and no figure is combined into a score.
 *
 * It also refuses inconsistent evidence: a blur whose bytes differ between
 * engines or browsers, or a prime count that is not the published one, stops
 * the summary instead of being summarized.
 *
 * --check recomputes the summary and SHA256SUMS and fails if either differs
 * from the files on disk.
 */
import { createHash } from 'node:crypto';
import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { KNOWN_COUNTS } from '../src/kernels/primes.js';

const ROOT = fileURLToPath(new URL('..', import.meta.url));
const RESULTS = join(ROOT, 'results');
const args = process.argv.slice(2);
const check = args.includes('--check');
const rawRoot = join(RESULTS, 'raw');
const dir = args.find((a) => !a.startsWith('--')) ?? join(rawRoot, readdirSync(rawRoot).sort().at(-1));

const reports = readdirSync(dir).filter((f) => f.endsWith('.json')).sort()
  .map((f) => ({ file: f, ...JSON.parse(readFileSync(join(dir, f), 'utf8')) }));
if (!reports.length) throw new Error(`No reports in ${dir}`);

const key = (r) => r.launcher.browser + (r.launcher.flags.includes('--enable-unsafe-webgpu') ? '-webgpu-flag' : '');
const median = (values) => {
  const s = [...values].sort((a, b) => a - b);
  const m = s.length >> 1;
  return s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2;
};
const round = (v) => (v === null || v === undefined ? v : Math.round(v * 1000) / 1000);
/** Pool samples grouped by launch: [[run1 samples], [run2 samples], ...]. */
function stat(byRun) {
  const all = byRun.flat().filter((v) => typeof v === 'number');
  if (!all.length) return null;
  return {
    median: round(median(all)), min: round(Math.min(...all)), max: round(Math.max(...all)), n: all.length,
    launches: byRun.filter((r) => r.length).map((r) => round(median(r))),
  };
}
const fail = (message) => { throw new Error(`Inconsistent evidence: ${message}`); };

/** Group the samples of every report of one configuration by a key. */
function collect(filter, extract) {
  const groups = new Map();
  for (const report of reports.filter(filter)) {
    for (const [id, fields, values] of extract(report)) {
      const g = groups.get(id) ?? { fields, runs: [] };
      g.runs.push(values);
      groups.set(id, g);
    }
  }
  return [...groups.values()];
}

const ordinary = (r) => r.launcher.mode === 'ordinary';
const isolated = (r) => r.launcher.mode === 'isolated';

// Browsers and the launches behind each configuration.
const browsers = {};
for (const r of reports) {
  const k = key(r);
  browsers[k] ??= { name: r.launcher.name, version: r.launcher.version, userAgent: r.browser.userAgent, flags: r.launcher.flags,
    hardwareConcurrency: r.browser.hardwareConcurrency, launches: new Set(), files: [] };
  browsers[k].launches.add(r.launcher.run);
  browsers[k].files.push(r.file);
}
for (const b of Object.values(browsers)) b.launches = b.launches.size;

const errors = reports.flatMap((r) => Object.entries(r.errors ?? {}).map(([suite, message]) => ({ file: r.file, suite, message })));
if (errors.length) fail(errors.map((e) => `${e.file} ${e.suite}: ${e.message}`).join('; '));

const responsiveness = collect((r) => ordinary(r) && r.results.responsiveness, (r) => {
  const modes = [...new Set(r.results.responsiveness.map((x) => x.mode))];
  return modes.map((mode) => {
    const rows = r.results.responsiveness.filter((x) => x.mode === mode);
    rows.forEach((x) => x.count === KNOWN_COUNTS[x.limit] || fail(`${r.file} ${mode} counted ${x.count}`));
    return [`${key(r)}|${mode}`, { browser: key(r), mode, limit: rows[0].limit }, rows];
  });
}).map(({ fields, runs }) => ({
  ...fields,
  ms: stat(runs.map((rows) => rows.map((x) => x.ms))),
  longestGapMs: stat(runs.map((rows) => rows.map((x) => x.longestGapMs))),
  longFrames: stat(runs.map((rows) => rows.map((x) => x.longFrames))),
  frames: stat(runs.map((rows) => rows.map((x) => x.frames))),
  longTasks: runs[0][0].longTasks ? stat(runs.map((rows) => rows.map((x) => x.longTasks.count))) : null,
}));

const messaging = collect((r) => ordinary(r) && r.results.messaging, (r) => r.results.messaging.map((m) =>
  [`${key(r)}|${m.bytes}|${m.mode}`, { browser: key(r), bytes: m.bytes, mode: m.mode }, m.roundTripMs]))
  .map(({ fields, runs }) => ({ ...fields, roundTripMs: stat(runs) }));

const load = collect((r) => ordinary(r) && r.results.compute, (r) => [[key(r), { browser: key(r) }, [r.results.compute.load]]])
  .map(({ fields, runs }) => ({
    ...fields,
    compileMs: stat(runs.map((x) => x.map((l) => l.compileMs))),
    instantiateMs: stat(runs.map((x) => x.map((l) => l.instantiateMs))),
    streamed: runs.every((x) => x.every((l) => l.streamed)),
    simd: runs.every((x) => x.every((l) => l.simd)),
  }));

const primes = collect((r) => ordinary(r) && r.results.compute, (r) => r.results.compute.primes.map((p) => {
  if (p.count !== KNOWN_COUNTS[p.limit]) fail(`${r.file} primes ${p.engine} ${p.limit}`);
  return [`${key(r)}|${p.engine}|${p.limit}`, { browser: key(r), engine: p.engine, limit: p.limit, count: p.count }, p.ms];
})).map(({ fields, runs }) => ({ ...fields, ms: stat(runs) }));

// Every blur of the same input and passes must be the same bytes, whatever ran it.
const hashes = new Map();
const noteHash = (file, what, w, h, passes, hash) => {
  const id = `${w}x${h}x${passes}`;
  if (hashes.has(id) && hashes.get(id) !== hash) fail(`${file} ${what} ${id} produced ${hash}, others ${hashes.get(id)}`);
  hashes.set(id, hash);
};

const blur = collect((r) => ordinary(r) && r.results.compute, (r) => r.results.compute.blur.map((b) => {
  noteHash(r.file, b.engine, b.width, b.height, b.passes, b.hash);
  return [`${key(r)}|${b.engine}|${b.width}`, { browser: key(r), engine: b.engine, size: b.width, passes: b.passes }, b.runs];
})).map(({ fields, runs }) => ({
  ...fields,
  totalMs: stat(runs.map((x) => x.map((s) => s.totalMs))),
  computeMs: stat(runs.map((x) => x.map((s) => s.computeMs))),
}));

const gpuReports = reports.filter((r) => ordinary(r) && r.results.gpu);
const gpuRuns = collect((r) => ordinary(r) && r.results.gpu?.available && r.results.gpu.runs?.length, (r) => r.results.gpu.runs.map((g) => {
  noteHash(r.file, g.engine, g.width, g.height, g.passes, g.hash);
  return [`${key(r)}|${g.engine}|${g.width}|${g.passes}`, { browser: key(r), engine: g.engine, size: g.width, passes: g.passes }, g.runs];
})).map(({ fields, runs }) => {
  const phases = Object.keys(runs[0][0]);
  return { ...fields, ...Object.fromEntries(phases.map((p) => [p, stat(runs.map((x) => x.map((s) => s[p])))])) };
});
const gpu = {
  setup: (() => {
    const setups = gpuReports.map((r) => r.results.gpu.setup).filter(Boolean);
    if (!setups.length) return null;
    return {
      adapter: setups[0].adapter, timestamps: setups[0].timestamps, limits: setups[0].limits,
      adapterMs: stat([setups.map((s) => s.adapterMs)]), deviceMs: stat([setups.map((s) => s.deviceMs)]), pipelineMs: stat([setups.map((s) => s.pipelineMs)]),
    };
  })(),
  runs: gpuRuns,
  unavailable: [...new Map(gpuReports.filter((r) => !r.results.gpu.runs?.length)
    .map((r) => [key(r), { browser: key(r), reason: r.results.gpu.reason ?? r.results.gpu.error ?? 'not available' }])).values()],
};

const sqlite = collect((r) => ordinary(r) && r.results.sqlite, (r) => r.results.sqlite.map((s) => {
  if (s.error) fail(`${r.file} sqlite: ${s.error}`);
  return [`${key(r)}|${s.open.vfs}|${s.memory}`, { browser: key(r), requested: s.memory ? 'memory' : 'opfs-sahpool', vfs: s.open.vfs, version: s.open.version }, s];
})).map(({ fields, runs }) => ({
  ...fields,
  fallbackReason: runs.map((s) => s.open.fallbackReason).find((x) => x && x !== 'In memory, as requested') ?? null,
  initMs: stat([runs.map((s) => s.open.initMs)]),
  insert100kMs: stat([runs.map((s) => s.insert.ms)]),
  queries: Object.fromEntries(Object.keys(runs[0].queries).map((q) => [q, { ms: stat(runs.map((s) => s.queries[q].ms)), plan: runs[0].queries[q].plan }])),
  indexMs: stat([runs.map((s) => s.index)]),
  exportBytes: runs[0].export.bytes,
  exportMs: stat([runs.map((s) => s.export.ms)]),
}));

const imageHashes = new Set(reports.filter((r) => ordinary(r) && r.results.image).map((r) => r.results.image.hash));
if (imageHashes.size > 1) fail(`image strips: ${[...imageHashes].join(', ')}`);
const image = collect((r) => ordinary(r) && r.results.image, (r) => r.results.image.runs.map((i) =>
  [`${key(r)}|${i.workers}`, { browser: key(r), workers: i.workers, width: i.width, height: i.height, filters: i.filters }, i.runs]))
  .map(({ fields, runs }) => ({
    ...fields,
    totalMs: stat(runs.map((x) => x.map((s) => s.totalMs))),
    copyMs: stat(runs.map((x) => x.map((s) => s.copyMs))),
    slowestStripMs: stat(runs.map((x) => x.map((s) => Math.max(...s.strips)))),
  }));

const shared = collect((r) => isolated(r) && r.results.shared?.available, (r) => r.results.shared.runs.map((s) =>
  [`${key(r)}|${s.engine}|${s.threads}`, { browser: key(r), engine: s.engine, threads: s.threads, limit: s.limit }, s.ms]))
  .map(({ fields, runs }) => ({ ...fields, ms: stat(runs) }));

// Capabilities: the status each configuration reported, ordinary and isolated pages side by side.
const capabilityRows = [];
const capabilities = { ordinary: {}, isolated: {} };
for (const r of reports.filter((x) => x.results.capabilities)) {
  const page = r.launcher.mode;
  const row = (capabilities[page][key(r)] ??= {});
  for (const c of r.results.capabilities) {
    if (!capabilityRows.some((x) => x.id === c.id)) capabilityRows.push({ group: c.group, id: c.id });
    if (row[c.id] && row[c.id] !== c.status) row[c.id] = 'varied';
    else row[c.id] = c.status;
  }
}

const first = reports[0];
const summary = {
  schema: 1,
  source: relative(ROOT, dir),
  collected: first.startedAt.slice(0, 10),
  machine: first.machine,
  statistic: 'Median of every sample of every launch, with minimum, maximum, sample count and the median of each launch.',
  browsers,
  responsiveness,
  messaging,
  compute: { load, primes, blur },
  gpu,
  sqlite,
  image,
  shared,
  capabilities: { rows: capabilityRows, ...capabilities },
  agreement: {
    blurHashes: Object.fromEntries([...hashes.entries()].sort()),
    imageHash: [...imageHashes][0] ?? null,
    primesMatchPublished: true,
  },
};

const text = JSON.stringify(summary, null, 1) + '\n';
const files = [...reports.map((r) => relative(RESULTS, join(dir, r.file))), 'summary.json'].sort();
const contents = (f) => (f === 'summary.json' ? text : readFileSync(join(RESULTS, f)));
const sums = files.map((f) => `${createHash('sha256').update(contents(f)).digest('hex')}  ${f}`).join('\n') + '\n';

if (check) {
  const same = (file, body) => { try { return readFileSync(file, 'utf8') === body; } catch { return false; } };
  const ok = same(join(RESULTS, 'summary.json'), text) && same(join(RESULTS, 'SHA256SUMS'), sums);
  console.log(ok ? 'results/summary.json and SHA256SUMS match the raw reports.' : 'results/summary.json or SHA256SUMS is stale: run node tools/summarize.mjs');
  process.exit(ok ? 0 : 1);
}
writeFileSync(join(RESULTS, 'summary.json'), text);
writeFileSync(join(RESULTS, 'SHA256SUMS'), sums);
console.log(`Summarized ${reports.length} reports from ${relative(ROOT, dir)} into results/summary.json`);
