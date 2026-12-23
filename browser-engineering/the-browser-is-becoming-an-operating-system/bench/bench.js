/**
 * The bench: every measurement in the article, run in this browser.
 *
 * Opened by hand, it waits for the Run button and keeps the report on the
 * page. Opened by bench/run.mjs with ?autorun=1&report=/results, it runs at
 * once and posts the report to the same server, which is how the editorial
 * measurements were collected.
 *
 * Every suite records its raw samples; summaries are computed later, by
 * tools/summarize.mjs, so nothing here decides what the numbers mean.
 */
import { inspect } from '../src/capabilities.js';
import { KNOWN_COUNTS } from '../src/kernels/primes.js';
import { fnv1a, syntheticImage } from '../src/kernels/image.js';
import { WorkerClient } from '../src/lab/worker-client.js';
import { frameMonitor, hasSchedulerYield, nextFrame, runChunked, runInWorker, runOnMain, YIELDS } from '../src/lab/responsiveness.js';
import { StripPool } from '../src/lab/parallel-image.js';
import { DEFAULT_PERSON, QUERIES } from '../src/lab/audit-log.js';
import { countPrimesShared, sharedMemoryAvailable } from '../src/lab/shared-primes.js';

const COMPUTE = new URL('../src/workers/compute.worker.js', import.meta.url);
const SQLITE = new URL('../src/workers/sqlite.worker.js', import.meta.url);
const CAPABILITIES = new URL('../src/workers/capabilities.worker.js', import.meta.url);

const params = new URLSearchParams(location.search);
const form = document.getElementById('form');
const status = document.getElementById('status');
const log = document.getElementById('log');
const download = document.getElementById('download');

const say = (text) => { status.textContent = text; log.textContent += text + '\n'; };
const range = (n) => Array.from({ length: n }, (_, i) => i);

const SUITES = {
  async capabilities() {
    const results = await inspect({ workerUrl: CAPABILITIES });
    return results.map(({ group, id, status: state, detail }) => ({ group, id, status: state, detail: detail ?? '' }));
  },

  async responsiveness({ samples }) {
    const limit = 5_000_000;
    const runs = [];
    const client = new WorkerClient(COMPUTE);
    try {
      await client.call('load');
      const modes = ['main', ...YIELDS.filter((y) => y !== 'scheduler' || hasSchedulerYield()).map((y) => `chunked-${y}`), 'worker'];
      for (const mode of modes) {
        for (const i of range(Math.min(samples, 3) + 1)) {
          say(`responsiveness: ${mode} ${i === 0 ? 'warm-up' : `sample ${i}`}`);
          await nextFrame();
          const monitor = frameMonitor();
          await nextFrame(); await nextFrame();
          monitor.mark();
          let result;
          if (mode === 'main') {
            result = runOnMain(limit);
          } else if (mode.startsWith('chunked-')) {
            result = await runChunked(limit, { chunk: 50000, method: mode.slice('chunked-'.length) });
          } else {
            result = await runInWorker(client, limit);
          }
          const frames = await monitor.stop();
          if (result.count !== KNOWN_COUNTS[limit]) throw new Error(`${mode}: wrong count ${result.count}`);
          if (i > 0) runs.push({ mode, limit, ...result, ...frames });
        }
      }
    } finally {
      client.terminate();
    }
    return runs;
  },

  async messaging({ samples }) {
    const client = new WorkerClient(COMPUTE);
    const runs = [];
    try {
      await client.call('ping', { payload: null });
      for (const bytes of [0, 1 << 20, 16 << 20, 64 << 20]) {
        for (const mode of ['copy', 'transfer']) {
          if (bytes === 0 && mode === 'transfer') continue;
          say(`messaging: ${bytes} bytes, ${mode}`);
          let buffer = bytes ? new ArrayBuffer(bytes) : null;
          const times = [];
          for (const i of range(samples * 2 + 2)) {
            const t0 = performance.now();
            const reply = await client.call('ping', { payload: buffer, transfer: mode === 'transfer' },
              { transfer: mode === 'transfer' && buffer ? [buffer] : [] });
            const ms = performance.now() - t0;
            if (mode === 'transfer' && buffer && buffer.byteLength !== 0) throw new Error('The buffer was not detached by transfer');
            buffer = reply.payload;
            if (bytes && buffer.byteLength !== bytes) throw new Error('The reply lost bytes');
            if (i >= 2) times.push(ms);
          }
          runs.push({ bytes, mode, roundTripMs: times });
        }
      }
    } finally {
      client.terminate();
    }
    return runs;
  },

  async compute({ samples }) {
    const client = new WorkerClient(COMPUTE);
    const out = { load: null, primes: [], blur: [] };
    try {
      out.load = await client.call('load');
      for (const limit of [1_000_000, 5_000_000, 10_000_000]) {
        for (const engine of ['js', 'wasm']) {
          say(`compute: primes below ${limit}, ${engine}`);
          const ms = [];
          for (const i of range(Math.min(samples, 3) + 1)) {
            const r = await client.call('primes', { engine, limit, chunk: limit });
            if (r.count !== KNOWN_COUNTS[limit]) throw new Error(`${engine}: wrong count ${r.count} below ${limit}`);
            if (i > 0) ms.push(r.ms);
          }
          out.primes.push({ engine, limit, count: KNOWN_COUNTS[limit], ms });
        }
      }
      for (const size of [512, 1024, 2048]) {
        const hashes = new Set();
        for (const engine of ['js', 'js-literal', 'wasm', 'simd']) {
          if (engine === 'simd' && !out.load.simd) continue;
          say(`compute: blur ${size}x${size}, ${engine}`);
          // Two warm-up runs: a JIT tiers a hot loop up over its first calls.
          const r = await client.call('blur', { engine, width: size, height: size, passes: 1, warmup: 2, samples, seed: 1 });
          hashes.add(r.hash);
          out.blur.push({ engine, width: size, height: size, passes: 1, hash: r.hash, inputHash: r.inputHash, runs: r.runs });
        }
        if (hashes.size !== 1) throw new Error(`blur ${size}: engines disagree (${[...hashes].join(', ')})`);
      }
    } finally {
      client.terminate();
    }
    return out;
  },

  async gpu({ samples }) {
    if (!('gpu' in navigator)) return { available: false, reason: 'navigator.gpu is not defined on this page' };
    const client = new WorkerClient(COMPUTE);
    const out = { available: true, setup: null, runs: [] };
    try {
      await client.call('load');
      const plan = [
        ...[512, 1024, 2048].map((size) => ({ size, passes: 1, engines: ['gpu'] })),
        { size: 1024, passes: 10, engines: ['js', 'wasm', 'simd', 'gpu'] },
        { size: 2048, passes: 10, engines: ['simd', 'gpu'] },
      ];
      for (const { size, passes, engines } of plan) {
        const hashes = new Set();
        for (const engine of engines) {
          say(`gpu: blur ${size}x${size} x${passes}, ${engine}`);
          const r = await client.call('blur', {
            engine, width: size, height: size, passes, warmup: engine === 'js' ? 2 : 1, samples: engine === 'js' ? Math.min(samples, 3) : samples, seed: 1,
          });
          if (r.setup) out.setup = r.setup;
          hashes.add(r.hash);
          out.runs.push({ engine, width: size, height: size, passes, hash: r.hash, runs: r.runs });
        }
        if (hashes.size !== 1) throw new Error(`gpu ${size} x${passes}: engines disagree (${[...hashes].join(', ')})`);
      }
    } catch (error) {
      out.available = error.name !== 'GpuUnavailable';
      out.error = `${error.name}: ${error.message}`;
    } finally {
      await client.call('release').catch(() => {});
      client.terminate();
    }
    return out;
  },

  async sqlite({ samples }) {
    const out = [];
    for (const memory of [true, false]) {
      const client = new WorkerClient(SQLITE);
      const record = { memory };
      try {
        say(`sqlite: ${memory ? 'memory' : 'opfs-sahpool'}`);
        if (!memory) await client.call('wipe');
        record.open = await client.call('open', { memory });
        const insert = await client.call('insert', { count: 100000 });
        record.insert = { rows: insert.inserted, ms: insert.ms };
        record.queries = {};
        for (const name of Object.keys(QUERIES)) {
          const values = name === 'person' ? { person: DEFAULT_PERSON } : {};
          const ms = [];
          let plan = null;
          for (const i of range(samples + 1)) {
            const r = await client.call('query', { name, values });
            if (i > 0) ms.push(r.ms);
            plan = r.plan;
          }
          record.queries[name] = { ms, plan };
        }
        record.index = (await client.call('index', { create: true })).ms;
        const ms = [];
        let plan = null;
        for (const i of range(samples + 1)) {
          const r = await client.call('query', { name: 'person', values: { person: DEFAULT_PERSON } });
          if (i > 0) ms.push(r.ms);
          plan = r.plan;
        }
        record.queries.personIndexed = { ms, plan };
        const t0 = performance.now();
        const exported = await client.call('export');
        record.export = { bytes: exported.bytes.byteLength, ms: performance.now() - t0 };
        record.facts = await client.call('describe');
        if (!memory) record.wipe = await client.call('wipe');
      } catch (error) {
        record.error = String(error.message);
      } finally {
        client.terminate();
      }
      out.push(record);
    }
    return out;
  },

  async image({ samples }) {
    const width = 2048, height = 2048;
    const source = syntheticImage(width, height, 7);
    const filters = [{ name: 'blur', passes: 2 }, { name: 'sharpen' }, { name: 'edges' }];
    const counts = [...new Set([1, 2, 4, 8].map((n) => Math.min(n, navigator.hardwareConcurrency || 1)))];
    const runs = [];
    const hashes = new Set();
    for (const workers of counts) {
      const pool = new StripPool(workers);
      try {
        say(`image: ${workers} worker(s)`);
        const times = [];
        for (const i of range(Math.min(samples, 3) + 1)) {
          const r = await pool.run(source, width, height, filters, { wasm: true });
          hashes.add(fnv1a(r.data));
          if (i > 0) times.push({ totalMs: r.timing.totalMs, copyMs: r.timing.copyMs, strips: r.timing.strips.map((s) => s.computeMs) });
        }
        runs.push({ workers, width, height, filters, runs: times });
      } finally {
        pool.terminate();
      }
    }
    if (hashes.size !== 1) throw new Error('Different worker counts produced different images');
    return { hash: [...hashes][0], runs };
  },

  async shared({ samples }) {
    if (!sharedMemoryAvailable()) {
      return { available: false, crossOriginIsolated: globalThis.crossOriginIsolated === true, sharedArrayBuffer: typeof SharedArrayBuffer === 'function' };
    }
    const limit = 10_000_000;
    const runs = [];
    const counts = [...new Set([1, 2, 4, 8, 16].map((n) => Math.min(n, navigator.hardwareConcurrency || 1)))];
    for (const engine of ['wasm', 'js']) {
      for (const threads of counts) {
        say(`shared: ${engine}, ${threads} thread(s)`);
        const ms = [];
        for (const i of range(Math.min(samples, 3) + 1)) {
          const r = await countPrimesShared({ limit, threads, engine }).done;
          if (r.count !== KNOWN_COUNTS[limit]) throw new Error(`shared ${engine} x${threads}: wrong count ${r.count}`);
          if (i > 0) ms.push(r.ms);
        }
        runs.push({ engine, threads, limit, ms });
      }
    }
    return { available: true, runs };
  },
};

async function run(suites, samples) {
  const report = {
    schema: 1,
    label: params.get('label') ?? '',
    startedAt: new Date().toISOString(),
    page: location.origin + location.pathname,
    browser: {
      userAgent: navigator.userAgent,
      brands: navigator.userAgentData?.brands?.map((b) => `${b.brand} ${b.version}`) ?? null,
      platform: navigator.userAgentData?.platform ?? null,
      hardwareConcurrency: navigator.hardwareConcurrency ?? null,
    },
    context: { isSecureContext, crossOriginIsolated: globalThis.crossOriginIsolated === true },
    config: { suites, samples },
    results: {},
    errors: {},
  };
  for (const name of suites) {
    const t0 = performance.now();
    try {
      report.results[name] = await SUITES[name]({ samples });
    } catch (error) {
      report.errors[name] = `${error.name}: ${error.message}`;
      say(`${name} failed: ${error.message}`);
    }
    say(`${name}: ${((performance.now() - t0) / 1000).toFixed(1)} s`);
  }
  report.finishedAt = new Date().toISOString();
  return report;
}

function blobLink(report) {
  download.disabled = false;
  download.onclick = () => {
    const url = URL.createObjectURL(new Blob([JSON.stringify(report, null, 2)], { type: 'application/json' }));
    const a = Object.assign(document.createElement('a'), { href: url, download: `bench-${Date.now()}.json` });
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };
}

async function start(suites, samples) {
  form.querySelector('button[type=submit]').disabled = true;
  log.textContent = '';
  const report = await run(suites, samples);
  blobLink(report);
  const target = params.get('report');
  if (target && target.startsWith('/') && !target.startsWith('//')) {
    await fetch(target, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(report) });
    say('Report sent to this server.');
  }
  say('Done.');
  form.querySelector('button[type=submit]').disabled = false;
  if (params.get('close') === '1') window.close();
}

form.addEventListener('submit', (event) => {
  event.preventDefault();
  const data = new FormData(form);
  const samples = Math.max(1, Math.min(20, Number(data.get('samples')) || 5));
  start(data.getAll('suite'), samples);
});

if (params.get('autorun') === '1') {
  const suites = (params.get('suites') ?? Object.keys(SUITES).join(',')).split(',').filter((s) => s in SUITES);
  start(suites, Math.max(1, Math.min(20, Number(params.get('samples')) || 5)));
}
