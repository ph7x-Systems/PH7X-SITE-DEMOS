/**
 * Count primes below `limit` with `threads` workers sharing one block of
 * memory. Only a cross-origin isolated page can do this: without isolation,
 * SharedArrayBuffer is not exposed and a shared WebAssembly.Memory cannot be
 * created, whatever the engine supports.
 */
export const THREADS_URL = new URL('../wasm/threads.wasm', import.meta.url);
export const SHARED_WORKER_URL = new URL('../workers/shared.worker.js', import.meta.url);

export function sharedMemoryAvailable() {
  return globalThis.crossOriginIsolated === true && typeof SharedArrayBuffer === 'function';
}

let threadsModule = null;

/**
 * Returns a handle: `progress()` reads finished chunks from shared memory,
 * `done` resolves with the result, `cancel()` terminates every thread.
 */
export function countPrimesShared({ limit, threads, engine = 'wasm', chunk = 50000,
  createWorker = () => new Worker(SHARED_WORKER_URL, { type: 'module' }) }) {
  if (!sharedMemoryAvailable()) throw new Error('This page is not cross-origin isolated, so it cannot share memory between threads');
  const memory = engine === 'wasm'
    ? new WebAssembly.Memory({ initial: 1, maximum: 1, shared: true })
    : new SharedArrayBuffer(12);
  const counters = new Int32Array(engine === 'wasm' ? memory.buffer : memory, 0, 3);
  const chunks = Math.ceil(limit / chunk);
  const workers = [];
  const started = performance.now();
  const done = (async () => {
    if (engine === 'wasm') {
      threadsModule ??= await WebAssembly.compileStreaming(fetch(THREADS_URL))
        .catch(async () => WebAssembly.compile(await (await fetch(THREADS_URL)).arrayBuffer()));
    }
    const results = await Promise.all(Array.from({ length: threads }, () => new Promise((resolve, reject) => {
      const worker = createWorker();
      workers.push(worker);
      worker.onmessage = ({ data }) => (data.type === 'error' ? reject(new Error(data.message)) : resolve(data));
      worker.onerror = (event) => reject(new Error(event.message || 'A worker failed to start'));
      worker.postMessage({ engine, memory, module: threadsModule, chunk, limit });
    })));
    const ms = performance.now() - started;
    workers.forEach((w) => w.terminate());
    return {
      count: Atomics.load(counters, 1),
      ms,
      perThread: results.map((r) => ({ primes: r.mine, ms: r.ms })),
      threads,
      engine,
      limit,
    };
  })();
  return {
    done,
    progress: () => Math.min(1, Atomics.load(counters, 2) / chunks),
    cancel: () => workers.forEach((w) => w.terminate()),
  };
}
