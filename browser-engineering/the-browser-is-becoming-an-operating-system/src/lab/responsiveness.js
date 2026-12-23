/**
 * The same computation three ways, and what the page's frames did meanwhile.
 *
 *   main     one synchronous call on the page's thread
 *   chunked  the same work on the page's thread, yielding between chunks
 *   worker   the work in a dedicated worker, progress by message
 *
 * The frame monitor counts requestAnimationFrame callbacks. A frame that does
 * not arrive is a frame the reader did not see: input, scrolling driven by
 * script, and every animation drawn by script stop with it.
 */
import { countPrimes } from '../kernels/primes.js';

export const LONG_FRAME_MS = 50;

/** Start counting frames; `stop()` returns what happened between `mark()` and `stop()`. */
export function frameMonitor() {
  const stamps = [];
  let running = true;
  let handle = 0;
  const tick = () => {
    stamps.push(performance.now());
    if (running) handle = requestAnimationFrame(tick);
  };
  handle = requestAnimationFrame(tick);

  const supportsLongTasks = typeof PerformanceObserver === 'function'
    && (PerformanceObserver.supportedEntryTypes ?? []).includes('longtask');
  const longTasks = [];
  const observer = supportsLongTasks ? new PerformanceObserver((list) => longTasks.push(...list.getEntries())) : null;
  observer?.observe({ type: 'longtask' });

  let from = performance.now();
  return {
    mark() { from = performance.now(); },
    async stop() {
      const to = performance.now();
      // Two more frames, so the gap that spans the end of the work is closed.
      await nextFrame(); await nextFrame();
      running = false;
      cancelAnimationFrame(handle);
      if (observer) { longTasks.push(...observer.takeRecords()); observer.disconnect(); }
      const before = stamps.filter((t) => t < from).at(-1) ?? from;
      const after = stamps.find((t) => t > to) ?? to;
      const window = [before, ...stamps.filter((t) => t >= from && t <= to), after];
      let longestGapMs = 0;
      let longFrames = 0;
      for (let i = 1; i < window.length; i++) {
        const gap = window[i] - window[i - 1];
        longestGapMs = Math.max(longestGapMs, gap);
        if (gap > LONG_FRAME_MS) longFrames++;
      }
      const tasks = longTasks.filter((e) => e.startTime + e.duration >= from && e.startTime <= to);
      return {
        durationMs: to - from,
        frames: window.length - 2,
        longestGapMs,
        longFrames,
        longTasks: supportsLongTasks ? { count: tasks.length, totalMs: tasks.reduce((s, e) => s + e.duration, 0) } : null,
      };
    },
  };
}

export const nextFrame = () => new Promise((resolve) => requestAnimationFrame(() => resolve()));

/**
 * Three ways to give the event loop a turn between chunks:
 *   scheduler   scheduler.yield(): the continuation keeps its priority
 *   message     a MessageChannel message: a new ordinary task
 *   timeout     setTimeout(0): a new task, clamped to at least 4 ms once nested
 * 'auto' is scheduler.yield() where it exists and a message elsewhere.
 */
export const YIELDS = Object.freeze(['scheduler', 'message', 'timeout']);
export const hasSchedulerYield = () => typeof globalThis.scheduler?.yield === 'function';
export const yieldMethod = (method = 'auto') => (method === 'auto' ? (hasSchedulerYield() ? 'scheduler' : 'message') : method);

// #region yield-to-the-event-loop
export function yieldToEventLoop(method = 'auto') {
  const how = yieldMethod(method);
  if (how === 'scheduler') return globalThis.scheduler.yield();
  if (how === 'timeout') return new Promise((resolve) => setTimeout(resolve, 0));
  return new Promise((resolve) => {
    const channel = new MessageChannel();
    channel.port1.onmessage = () => { channel.port1.close(); resolve(); };
    channel.port2.postMessage(0);
  });
}
// #endregion

export function runOnMain(limit) {
  const t0 = performance.now();
  const count = countPrimes(0, limit);
  return { count, ms: performance.now() - t0 };
}

/** The same count in chunks, yielding after each. `signal` cancels between chunks. */
export async function runChunked(limit, { chunk = 50000, method = 'auto', onProgress, signal } = {}) {
  const how = yieldMethod(method);
  if (how === 'scheduler' && !hasSchedulerYield()) throw new Error('scheduler.yield() is not available in this browser');
  const t0 = performance.now();
  let count = 0;
  let yields = 0;
  for (let from = 0; from < limit; from += chunk) {
    if (signal?.aborted) throw Object.assign(new Error('Stopped'), { name: 'AbortError' });
    count += countPrimes(from, Math.min(limit, from + chunk));
    onProgress?.(Math.min(limit, from + chunk) / limit);
    await yieldToEventLoop(how);
    yields++;
  }
  return { count, ms: performance.now() - t0, yields, method: how };
}

/** The same count in a worker, through a WorkerClient for compute.worker.js. */
export async function runInWorker(client, limit, { chunk = 250000, onProgress } = {}) {
  const t0 = performance.now();
  const result = await client.call('primes', { engine: 'js', limit, chunk }, {
    progress: (p) => onProgress?.(p.done / p.total),
  });
  return { count: result.count, ms: performance.now() - t0, workerMs: result.ms };
}
