/**
 * A thread of the shared-memory laboratory. It receives the shared memory once
 * and claims chunks of the range from a counter every thread can see, so no
 * message passes while the work runs: the page reads progress from the same
 * memory.
 *
 * engine 'js':   Atomics.add on an Int32Array over a SharedArrayBuffer
 * engine 'wasm': i32.atomic.rmw.add in threads.wasm over a shared WebAssembly.Memory
 */
import { countPrimes } from '../kernels/primes.js';

self.onmessage = async ({ data }) => {
  const { engine, memory, module, chunk, limit } = data;
  try {
    const t0 = performance.now();
    let mine = 0;
    if (engine === 'wasm') {
      const instance = await WebAssembly.instantiate(module, { env: { memory } });
      mine = instance.exports.work(chunk, limit);
    } else {
      // #region claim-work-with-atomics
      const counters = new Int32Array(memory);
      for (;;) {
        const from = Atomics.add(counters, 0, 1) * chunk;
        if (from >= limit) break;
        const found = countPrimes(from, Math.min(limit, from + chunk));
        Atomics.add(counters, 1, found);
        Atomics.add(counters, 2, 1);
        mine += found;
      }
      // #endregion
    }
    postMessage({ type: 'result', mine, ms: performance.now() - t0 });
  } catch (error) {
    postMessage({ type: 'error', message: String(error?.message ?? error) });
  }
};
