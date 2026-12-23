/**
 * Filter an image in parallel strips, one per worker, without shared memory.
 *
 * Each strip is copied out with the context rows its filters need, the copy
 * is transferred (moved, not cloned) to a worker, and the worker transfers
 * back only the rows it owns. Copies happen twice per strip, on this thread;
 * the filtering happens on the workers.
 */
import { stripRange } from '../kernels/image.js';

export const IMAGE_WORKER_URL = new URL('../workers/image.worker.js', import.meta.url);

export class StripPool {
  /** `create` returns a new image worker; the default loads it from IMAGE_WORKER_URL. */
  constructor(size, create = () => new Worker(IMAGE_WORKER_URL, { type: 'module' })) {
    this.create = create;
    this.workers = [];
    this.pending = new Set();
    this.resize(size);
  }

  resize(size) {
    while (this.workers.length > size) this.workers.pop().terminate();
    while (this.workers.length < size) this.workers.push(this.create());
  }

  /** Stop every worker at once, including any strip still being filtered; a run in progress rejects. */
  terminate() {
    this.workers.forEach((w) => w.terminate());
    this.workers = [];
    const stopped = Object.assign(new Error('Stopped'), { name: 'AbortError' });
    this.pending.forEach((reject) => reject(stopped));
    this.pending.clear();
  }

  /**
   * Returns { data, timing } where timing separates the copies made on this
   * thread from each worker's own computation.
   */
  async run(image, width, height, filters, { wasm = true } = {}) {
    const n = Math.max(1, Math.min(this.workers.length, height));
    const rows = Math.ceil(height / n);
    const out = new Uint8Array(width * height * 4);
    const started = performance.now();
    let copyMs = 0;
    const jobs = [];
    for (let i = 0; i < n; i++) {
      const y0 = i * rows, y1 = Math.min(height, y0 + rows);
      if (y0 >= y1) break;
      const { from, to } = stripRange(height, y0, y1, filters);
      const c0 = performance.now();
      const strip = image.slice(from * width * 4, to * width * 4);
      copyMs += performance.now() - c0;
      const worker = this.workers[i];
      jobs.push(new Promise((resolve, reject) => {
        this.pending.add(reject);
        const settle = (fn, value) => { this.pending.delete(reject); fn(value); };
        worker.onmessage = ({ data }) => {
          if (data.type === 'error') return settle(reject, new Error(data.message));
          const c1 = performance.now();
          out.set(new Uint8Array(data.buffer), y0 * width * 4);
          copyMs += performance.now() - c1;
          settle(resolve, { rows: y1 - y0, computeMs: data.computeMs, loadMs: data.loadMs, simd: data.simd });
        };
        worker.onerror = (event) => settle(reject, new Error(event.message || 'A worker failed'));
        worker.postMessage({ id: i, buffer: strip.buffer, width, height: to - from, keepFrom: y0 - from, keepTo: y1 - from, filters, wasm },
          [strip.buffer]);
      }));
    }
    const strips = await Promise.all(jobs);
    return { data: out, timing: { totalMs: performance.now() - started, copyMs, strips } };
  }
}
