/**
 * Load src/wasm/kernels.wasm and wrap its exports in the same signatures as
 * the JavaScript kernels.
 *
 * Compilation and instantiation are timed separately: both are a cost the
 * reader pays once per page, and a benchmark that hides them flatters
 * WebAssembly for short runs.
 */
import { FEATURE_MODULES } from './features.js';

export const KERNELS_URL = new URL('./kernels.wasm', import.meta.url);
const BASE = 32;
const PAGE = 65536;
const align = (n) => (n + 15) & ~15;

/** True when the engine accepts 128-bit SIMD (it validates i8x16.popcnt, the last opcode added). */
export const simdSupported = () => WebAssembly.validate(FEATURE_MODULES.simd);

/**
 * `source` is a URL (fetched, streamed where the server sends application/wasm)
 * or the bytes themselves (Node tests).
 */
export async function loadKernels(source = KERNELS_URL) {
  const started = performance.now();
  let module;
  let streamed = false;
  if (source instanceof URL || typeof source === 'string') {
    // #region compile-streaming
    if (typeof WebAssembly.compileStreaming === 'function') {
      try {
        module = await WebAssembly.compileStreaming(fetch(source));
        streamed = true;
      } catch {
        // A server that does not label the file application/wasm makes streaming fail; fall back to bytes.
      }
    }
    if (!module) {
      const response = await fetch(source);
      if (!response.ok) throw new Error(`kernels.wasm: HTTP ${response.status}`);
      module = await WebAssembly.compile(await response.arrayBuffer());
    }
    // #endregion
  } else {
    module = await WebAssembly.compile(source);
  }
  const compiled = performance.now();
  const instance = await WebAssembly.instantiate(module, {});
  const ready = performance.now();
  return new Kernels(instance.exports, {
    compileMs: compiled - started,
    instantiateMs: ready - compiled,
    streamed,
  });
}

export class Kernels {
  constructor(exports, timing) {
    this.exports = exports;
    this.timing = timing;
    this.simd = simdSupported();
  }

  get memory() { return this.exports.memory; }

  countPrimes(from, to) { return this.exports.count_primes(from, to); }

  /** Make linear memory at least `bytes` long. Growth is the only allocation WebAssembly does here. */
  reserve(bytes) {
    const needed = Math.ceil(bytes / PAGE) - this.memory.buffer.byteLength / PAGE;
    if (needed > 0) this.memory.grow(needed);
  }

  /**
   * `passes` blur passes over an RGBA image held in JavaScript.
   * Returns the output and three timings: copying in, computing, copying out.
   */
  blur(src, width, height, passes = 1, { simd = this.simd } = {}) {
    if (simd && !this.simd) throw new Error('This engine does not support WebAssembly SIMD');
    const size = width * height * 4;
    const a = BASE, b = align(a + size), p = align(b + size);
    this.reserve(p + (width + 4) * (height + 4) * 4);
    const t0 = performance.now();
    new Uint8Array(this.memory.buffer, a, size).set(src);
    const t1 = performance.now();
    const kernel = simd ? this.exports.blur_simd : this.exports.blur_scalar;
    let input = a, output = b;
    for (let i = 0; i < passes; i++) {
      this.exports.pad(input, p, width, height);
      kernel(p, output, width, height);
      [input, output] = [output, input];
    }
    const t2 = performance.now();
    const out = new Uint8Array(this.memory.buffer, input, size).slice();
    const t3 = performance.now();
    return { data: out, copyInMs: t1 - t0, computeMs: t2 - t1, copyOutMs: t3 - t2 };
  }
}
