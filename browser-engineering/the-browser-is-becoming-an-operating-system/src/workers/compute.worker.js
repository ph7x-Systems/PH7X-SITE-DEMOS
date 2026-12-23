/**
 * The laboratories' compute worker: every timed CPU and GPU run happens here,
 * off the page's main thread.
 *
 * Messages in:  { id, type, ...arguments }
 * Messages out: { id, type: 'progress' | 'result' | 'error', ... }
 *
 * Cancellation is the page terminating this worker. A synchronous loop cannot
 * read a message until it finishes, so a flag sent by postMessage would arrive
 * after the work it was meant to stop.
 */
import { countPrimes } from '../kernels/primes.js';
import { blur, blurPaddedLiteral, fnv1a, syntheticImage } from '../kernels/image.js';
import { loadKernels } from '../wasm/load.js';
import { createGpuBlur, GpuUnavailable } from '../gpu/blur.js';

let kernels = null;
let gpu = null;
let image = null;

async function wasm() {
  if (!kernels) kernels = await loadKernels();
  return kernels;
}

function testImage(width, height, seed) {
  if (!image || image.width !== width || image.height !== height || image.seed !== seed) {
    image = { width, height, seed, data: syntheticImage(width, height, seed) };
  }
  return image.data;
}

const handlers = {
  async load() {
    const k = await wasm();
    return { ...k.timing, simd: k.simd };
  },

  async primes({ id, engine, limit, chunk = 250000 }) {
    const k = engine === 'wasm' ? await wasm() : null;
    const count = k ? (a, b) => k.countPrimes(a, b) : countPrimes;
    const started = performance.now();
    let total = 0;
    for (let from = 0; from < limit; from += chunk) {
      total += count(from, Math.min(limit, from + chunk));
      postMessage({ id, type: 'progress', done: Math.min(limit, from + chunk), total: limit });
    }
    return { engine, limit, count: total, ms: performance.now() - started };
  },

  async blur({ engine, width, height, passes = 1, warmup = 1, samples = 5, seed }) {
    const src = testImage(width, height, seed);
    const runs = [];
    let hash = null;
    let setup = null;
    if (engine === 'gpu' && !gpu) {
      gpu = await createGpuBlur(self.navigator?.gpu);
      setup = { ...gpu.setup, timestamps: gpu.timestamps, adapter: gpu.adapter, limits: gpu.limits };
    }
    const k = engine === 'wasm' || engine === 'simd' ? await wasm() : null;
    for (let i = 0; i < warmup + samples; i++) {
      const t0 = performance.now();
      let run;
      if (engine === 'js' || engine === 'js-literal') {
        const data = blur(src, width, height, passes, engine === 'js' ? undefined : blurPaddedLiteral);
        run = { data, computeMs: performance.now() - t0 };
      } else if (k) {
        run = k.blur(src, width, height, passes, { simd: engine === 'simd' });
      } else if (engine === 'gpu') {
        run = await gpu.run(src, width, height, passes);
      } else {
        throw new Error('Unknown engine ' + engine);
      }
      const totalMs = performance.now() - t0;
      const digest = fnv1a(run.data);
      if (hash && digest !== hash) throw new Error(`Run ${i + 1} produced different bytes (${digest}, expected ${hash})`);
      hash = digest;
      if (i >= warmup) {
        const { data, ...timing } = run;
        runs.push({ totalMs, ...timing });
      }
    }
    return { engine, width, height, passes, hash, inputHash: fnv1a(src), runs, setup };
  },

  /** Echo a payload so the page can time a round trip, copied or transferred. */
  async ping({ payload, transfer }) {
    return { payload, transfer: transfer && payload ? [payload] : [] };
  },

  async release() {
    gpu?.destroy();
    gpu = null;
    image = null;
    return {};
  },
};

self.onmessage = async ({ data }) => {
  const { id, type } = data;
  try {
    const result = await handlers[type](data);
    const { transfer = [], ...rest } = result ?? {};
    postMessage({ id, type: 'result', ...rest }, transfer);
  } catch (error) {
    postMessage({
      id,
      type: 'error',
      name: error instanceof GpuUnavailable ? 'GpuUnavailable' : error?.name ?? 'Error',
      message: String(error?.message ?? error),
    });
  }
};
