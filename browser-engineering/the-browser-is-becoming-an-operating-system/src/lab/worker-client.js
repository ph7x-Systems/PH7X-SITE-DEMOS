/**
 * A request and reply channel over one dedicated module worker.
 *
 * Every worker in this project answers { id, type, ...arguments } with
 * { id, type: 'progress' | 'result' | 'error', ... }. This wraps that in
 * promises. `terminate()` is the only way to stop a computation in flight,
 * and it rejects whatever was still pending.
 */
export class WorkerClient {
  /**
   * `source` is the worker's module URL, or a function returning a new Worker.
   * A bundler that rewrites worker URLs needs the literal
   * `new Worker(new URL('…', import.meta.url), { type: 'module' })`, so the
   * site passes that as a function.
   */
  constructor(source) {
    this.next = 0;
    this.pending = new Map();
    this.worker = typeof source === 'function' ? source() : new Worker(source, { type: 'module' });
    this.worker.onmessage = ({ data }) => {
      const call = this.pending.get(data.id);
      if (!call) return;
      if (data.type === 'progress') { call.progress?.(data); return; }
      this.pending.delete(data.id);
      if (data.type === 'error') call.reject(Object.assign(new Error(data.message), { name: data.name ?? 'Error' }));
      else call.resolve(data);
    };
    this.worker.onerror = (event) => {
      event.preventDefault?.();
      this.fail(new Error(event.message || 'The worker failed to start'));
    };
  }

  /** Send one request. `transfer` lists buffers to move rather than copy. */
  call(type, args = {}, { progress, transfer = [] } = {}) {
    if (!this.worker) return Promise.reject(new Error('The worker was stopped'));
    const id = ++this.next;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject, progress });
      this.worker.postMessage({ id, type, ...args }, transfer);
    });
  }

  fail(error) {
    for (const call of this.pending.values()) call.reject(error);
    this.pending.clear();
  }

  terminate() {
    this.worker?.terminate();
    this.worker = null;
    this.fail(Object.assign(new Error('Stopped'), { name: 'AbortError' }));
  }
}
