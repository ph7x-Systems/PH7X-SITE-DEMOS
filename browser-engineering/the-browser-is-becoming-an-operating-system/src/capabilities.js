/**
 * What this browser can actually do, established by feature detection.
 *
 * Every check calls or validates the thing it names: a WebAssembly feature is
 * a module the engine must accept, OPFS is a directory the page must open,
 * WebGPU is an adapter the browser must return. Nothing is inferred from the
 * user agent string, and nothing leaves the page: `inspect()` returns plain
 * data and the caller decides what to show.
 *
 * Statuses:
 *   available        the interface is present and the check succeeded
 *   unavailable      the interface is absent, or the check failed
 *   isolation        the engine implements it, but this page is not cross-origin isolated
 *   permission       present; each use asks the person (or a policy) first
 */
import { FEATURE_MODULES } from './wasm/features.js';

const MINIMAL_MODULE = new Uint8Array([0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00]);
const g = globalThis;
const yes = (detail = '') => ({ status: 'available', detail });
const no = (detail = '') => ({ status: 'unavailable', detail });
const validate = (bytes) => typeof WebAssembly === 'object' && WebAssembly.validate(bytes);
/** An amount of storage in the binary unit it is counted in: a use of a few kilobytes read 0.000 GiB. */
export function size(n) {
  const units = ['bytes', 'KiB', 'MiB', 'GiB', 'TiB'];
  let i = 0;
  while (n >= 1024 && i < units.length - 1) { n /= 1024; i++; }
  return i ? `${n.toFixed(n < 10 ? 1 : 0)} ${units[i]}` : `${n} bytes`;
}

function workerProbe(create, timeout = 5000) {
  return new Promise((resolve) => {
    let worker;
    const timer = setTimeout(() => { worker?.terminate(); resolve(null); }, timeout);
    try {
      worker = create();
      worker.onmessage = ({ data }) => { clearTimeout(timer); worker.terminate(); resolve(data); };
      worker.onerror = () => { clearTimeout(timer); worker.terminate(); resolve(null); };
    } catch {
      clearTimeout(timer);
      resolve(null);
      return;
    }
    worker.postMessage(null);
  });
}

function moduleWorkers() {
  // The options dictionary is read before the URL is parsed, so the getter
  // runs only in an engine that knows the `type` member. 'blob://' is an
  // invalid URL: no request is made and the constructor throws.
  let supported = false;
  try { new Worker('blob://', { get type() { supported = true; return 'module'; } }).terminate(); } catch { /* expected */ }
  return supported;
}

function canvasContext(kind) {
  const canvas = g.document?.createElement('canvas');
  if (!canvas) return no('No document in this context');
  const context = canvas.getContext(kind);
  if (!context) return no(`getContext('${kind}') returned null`);
  // Release a GL context at once rather than waiting for garbage collection.
  context.getExtension?.('WEBGL_lose_context')?.loseContext();
  return yes();
}

/**
 * Each entry: [group, id, label, how, check]. `how` is the expression a
 * reader can paste into a console to repeat the check.
 */
export const CHECKS = [
  ['Computation', 'wasm', 'WebAssembly', 'WebAssembly.validate(<empty module>)', () => (validate(MINIMAL_MODULE) ? yes() : no())],
  ['Computation', 'wasm-streaming', 'Streaming compilation', "typeof WebAssembly.compileStreaming === 'function'",
    () => (typeof WebAssembly?.compileStreaming === 'function' ? yes() : no())],
  ['Computation', 'wasm-simd', 'WebAssembly SIMD (128-bit)', 'WebAssembly.validate(<i8x16.popcnt>)', () => (validate(FEATURE_MODULES.simd) ? yes() : no())],
  ['Computation', 'wasm-relaxed-simd', 'Relaxed SIMD', 'WebAssembly.validate(<i32x4.relaxed_trunc_f32x4_s>)',
    () => (validate(FEATURE_MODULES.relaxedSimd) ? yes() : no())],
  ['Computation', 'wasm-threads', 'WebAssembly threads (shared memory)', 'WebAssembly.validate(<shared memory>), then structuredClone(new WebAssembly.Memory({shared: true}))',
    () => {
      if (!validate(FEATURE_MODULES.threads)) return no('The engine rejects shared memory');
      const isolation = { status: 'isolation', detail: 'The engine runs threads, but this page cannot hand shared memory to a worker without cross-origin isolation' };
      let memory;
      try { memory = new WebAssembly.Memory({ initial: 1, maximum: 1, shared: true }); } catch { return isolation; }
      // Some engines construct shared memory on any page; what needs isolation is sending it to another thread.
      try { structuredClone(memory); } catch { return isolation; }
      return yes('Shared memory created and sendable to a worker');
    }],
  ['Computation', 'wasm-exceptions', 'Exception handling (exnref)', 'WebAssembly.validate(<try_table>)', () => (validate(FEATURE_MODULES.exceptions) ? yes() : no())],
  ['Computation', 'wasm-tail-calls', 'Tail calls', 'WebAssembly.validate(<return_call>)', () => (validate(FEATURE_MODULES.tailCalls) ? yes() : no())],
  ['Computation', 'wasm-gc', 'Garbage collection', 'WebAssembly.validate(<struct type>)', () => (validate(FEATURE_MODULES.gc) ? yes() : no())],
  ['Computation', 'wasm-memory64', 'Memory64', 'WebAssembly.validate(<memory i64>)', () => (validate(FEATURE_MODULES.memory64) ? yes() : no())],
  ['Computation', 'wasm-jspi', 'JavaScript Promise Integration', "typeof WebAssembly.Suspending === 'function'",
    () => (typeof WebAssembly?.Suspending === 'function' && typeof WebAssembly?.promising === 'function' ? yes() : no())],

  ['Concurrency', 'workers', 'Dedicated workers', "typeof Worker === 'function'", () => (typeof g.Worker === 'function' ? yes() : no())],
  ['Concurrency', 'module-workers', 'Module workers', "new Worker(url, {type: 'module'})", () => (typeof g.Worker === 'function' && moduleWorkers() ? yes() : no())],
  ['Concurrency', 'shared-workers', 'Shared workers', "typeof SharedWorker === 'function'", () => (typeof g.SharedWorker === 'function' ? yes() : no())],
  ['Concurrency', 'logical-processors', 'Logical processors reported', 'navigator.hardwareConcurrency',
    () => (g.navigator?.hardwareConcurrency ? yes(String(g.navigator.hardwareConcurrency)) : no())],
  ['Concurrency', 'sab', 'SharedArrayBuffer', "typeof SharedArrayBuffer === 'function'",
    () => (typeof g.SharedArrayBuffer === 'function' ? yes() : { status: 'isolation', detail: 'Exposed only to cross-origin isolated pages' })],
  ['Concurrency', 'atomics-wait-async', 'Atomics.waitAsync', "typeof Atomics.waitAsync === 'function'", () => (typeof g.Atomics?.waitAsync === 'function' ? yes() : no())],
  ['Concurrency', 'offscreen-canvas', 'OffscreenCanvas (2D)', "new OffscreenCanvas(1, 1).getContext('2d')",
    () => (typeof g.OffscreenCanvas === 'function' && new OffscreenCanvas(1, 1).getContext('2d') ? yes() : no())],
  ['Concurrency', 'scheduler-yield', 'scheduler.yield()', "typeof scheduler.yield === 'function'", () => (typeof g.scheduler?.yield === 'function' ? yes() : no())],
  ['Concurrency', 'scheduler-post-task', 'scheduler.postTask()', "typeof scheduler.postTask === 'function'", () => (typeof g.scheduler?.postTask === 'function' ? yes() : no())],
  ['Concurrency', 'long-tasks', 'Long task entries', "PerformanceObserver.supportedEntryTypes.includes('longtask')",
    () => (g.PerformanceObserver?.supportedEntryTypes?.includes('longtask') ? yes() : no())],
  ['Concurrency', 'long-animation-frames', 'Long animation frame entries', "PerformanceObserver.supportedEntryTypes.includes('long-animation-frame')",
    () => (g.PerformanceObserver?.supportedEntryTypes?.includes('long-animation-frame') ? yes() : no())],

  ['Graphics', 'canvas-2d', 'Canvas 2D', "canvas.getContext('2d')", () => canvasContext('2d')],
  ['Graphics', 'webgl', 'WebGL', "canvas.getContext('webgl')", () => canvasContext('webgl')],
  ['Graphics', 'webgl2', 'WebGL 2', "canvas.getContext('webgl2')", () => canvasContext('webgl2')],
  ['Graphics', 'webgpu', 'WebGPU', "'gpu' in navigator", () => ('gpu' in (g.navigator ?? {}) ? yes() : no('navigator.gpu is not defined'))],
  ['Graphics', 'webgpu-adapter', 'WebGPU adapter', 'await navigator.gpu.requestAdapter()',
    async () => {
      if (!g.navigator?.gpu) return no('No WebGPU interface');
      const adapter = await g.navigator.gpu.requestAdapter();
      if (!adapter) return no('requestAdapter() returned null');
      const features = ['timestamp-query', 'shader-f16'].filter((f) => adapter.features.has(f));
      return yes(`max ${adapter.limits.maxComputeInvocationsPerWorkgroup} invocations per workgroup; `
        + `${Math.round(adapter.limits.maxStorageBufferBindingSize / 1048576)} MiB per storage binding`
        + (features.length ? `; ${features.join(', ')}` : ''));
    }],

  ['Storage', 'indexeddb', 'IndexedDB', "typeof indexedDB === 'object'", () => (typeof g.indexedDB === 'object' && g.indexedDB ? yes() : no())],
  ['Storage', 'cache-api', 'Cache API', "'caches' in self", () => ('caches' in g ? yes() : no())],
  ['Storage', 'opfs', 'Origin private file system', 'await navigator.storage.getDirectory()',
    async () => {
      if (!g.navigator?.storage?.getDirectory) return no('navigator.storage.getDirectory is not defined');
      try { await g.navigator.storage.getDirectory(); return yes(); } catch (error) { return no(String(error?.name ?? error)); }
    }],
  ['Storage', 'file-pickers', 'File System Access pickers', "typeof showOpenFilePicker === 'function'",
    () => (typeof g.showOpenFilePicker === 'function' ? { status: 'permission', detail: 'Each file or folder is chosen by the person' } : no())],
  ['Storage', 'storage-estimate', 'Storage estimate', 'await navigator.storage.estimate()',
    async () => {
      if (!g.navigator?.storage?.estimate) return no();
      const { quota, usage } = await g.navigator.storage.estimate();
      return yes(`${size(usage ?? 0)} used of ${size(quota ?? 0)} offered to this origin`);
    }],
  ['Storage', 'storage-persisted', 'Persistent storage', 'await navigator.storage.persisted()',
    async () => {
      if (!g.navigator?.storage?.persisted) return no();
      return (await g.navigator.storage.persisted())
        ? yes('This origin is exempt from eviction under storage pressure')
        : { status: 'permission', detail: 'Not granted: this origin\u2019s data is best effort and can be evicted' };
    }],

  ['Network', 'service-workers', 'Service workers', "'serviceWorker' in navigator", () => ('serviceWorker' in (g.navigator ?? {}) ? yes() : no())],
  ['Network', 'background-sync', 'Background Sync', "'SyncManager' in self", () => ('SyncManager' in g ? yes() : no())],
  ['Network', 'periodic-sync', 'Periodic Background Sync', "'PeriodicSyncManager' in self", () => ('PeriodicSyncManager' in g ? yes() : no())],
  ['Network', 'websocket', 'WebSockets', "typeof WebSocket === 'function'", () => (typeof g.WebSocket === 'function' ? yes() : no())],
  ['Network', 'websocket-stream', 'WebSocketStream', "typeof WebSocketStream === 'function'", () => (typeof g.WebSocketStream === 'function' ? yes() : no())],
  ['Network', 'webtransport', 'WebTransport', "typeof WebTransport === 'function'", () => (typeof g.WebTransport === 'function' ? yes() : no())],
  ['Network', 'online', 'Network reported online', 'navigator.onLine',
    () => (g.navigator?.onLine ? yes('The browser believes a network is available') : no('The browser reports no network'))],

  ['Security', 'secure-context', 'Secure context', 'isSecureContext', () => (g.isSecureContext ? yes() : no('Many APIs on this list need HTTPS'))],
  ['Security', 'cross-origin-isolated', 'Cross-origin isolated', 'crossOriginIsolated',
    () => (g.crossOriginIsolated ? yes() : no('This page is not served with COOP and COEP'))],
  ['Security', 'web-crypto', 'Web Crypto', "typeof crypto.subtle === 'object'", () => (typeof g.crypto?.subtle === 'object' ? yes() : no())],
  ['Security', 'memory-measurement', 'Memory measurement', "typeof performance.measureUserAgentSpecificMemory === 'function'",
    () => (typeof g.performance?.measureUserAgentSpecificMemory === 'function'
      ? (g.crossOriginIsolated ? yes() : { status: 'isolation', detail: 'Present, but only usable when cross-origin isolated' })
      : no())],
  ['Security', 'webusb', 'WebUSB', "'usb' in navigator", () => ('usb' in (g.navigator ?? {}) ? { status: 'permission', detail: 'Each device is chosen by the person' } : no())],
  ['Security', 'web-serial', 'Web Serial', "'serial' in navigator", () => ('serial' in (g.navigator ?? {}) ? { status: 'permission', detail: 'Each port is chosen by the person' } : no())],
  ['Security', 'webhid', 'WebHID', "'hid' in navigator", () => ('hid' in (g.navigator ?? {}) ? { status: 'permission', detail: 'Each device is chosen by the person' } : no())],
  ['Security', 'web-bluetooth', 'Web Bluetooth', "'bluetooth' in navigator",
    () => ('bluetooth' in (g.navigator ?? {}) ? { status: 'permission', detail: 'Each device is chosen by the person' } : no())],
];

/** Checks that only a dedicated worker can answer. */
export const WORKER_CHECKS = [
  ['Concurrency', 'worker-offscreen', 'OffscreenCanvas in a worker', "typeof OffscreenCanvas === 'function' (worker)", (w) => w.offscreenCanvas],
  ['Graphics', 'worker-webgpu', 'WebGPU in a worker', "'gpu' in navigator (worker)", (w) => w.webgpu],
  ['Storage', 'opfs-sync', 'OPFS synchronous access', 'createSyncAccessHandle() (worker)', (w) => w.syncAccessHandleWorks],
];

/**
 * Run every check. `createWorker` returns a new capabilities.worker.js (or
 * pass its module URL as `workerUrl`); without either, the worker-only checks
 * are reported as not run.
 */
export async function inspect({ workerUrl, createWorker, onResult } = {}) {
  const results = [];
  const emit = (r) => { results.push(r); onResult?.(r); };
  for (const [group, id, label, how, check] of CHECKS) {
    let outcome;
    try { outcome = await check(); } catch (error) { outcome = no(String(error?.message ?? error)); }
    emit({ group, id, label, how, ...outcome });
  }
  const create = createWorker ?? (workerUrl ? () => new Worker(workerUrl, { type: 'module' }) : null);
  const worker = create && typeof g.Worker === 'function' ? await workerProbe(create) : null;
  for (const [group, id, label, how, pick] of WORKER_CHECKS) {
    if (!worker) emit({ group, id, label, how, status: 'unavailable', detail: 'The worker probe did not run' });
    else emit({ group, id, label, how, ...(pick(worker) ? yes() : no(id === 'opfs-sync' && worker.syncAccessHandleError ? worker.syncAccessHandleError : '')) });
  }
  return results;
}

export const STATUS_LABELS = Object.freeze({
  available: 'Available',
  unavailable: 'Not available',
  isolation: 'Needs isolation',
  permission: 'Needs permission',
});
