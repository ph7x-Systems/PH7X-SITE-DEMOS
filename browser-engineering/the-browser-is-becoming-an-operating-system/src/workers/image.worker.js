/**
 * One strip of an image, filtered in a worker.
 *
 * The page sends the strip with the rows of context its filters need above
 * and below (stripRange in src/kernels/image.js), transferring the buffer
 * rather than copying it. The worker returns only the rows it owns, again by
 * transfer. The blur uses WebAssembly SIMD where the engine has it.
 */
import { applyFilters } from '../kernels/image.js';
import { loadKernels } from '../wasm/load.js';

let kernels = null;

self.onmessage = async ({ data }) => {
  const { id, buffer, width, height, keepFrom, keepTo, filters, wasm } = data;
  try {
    const t0 = performance.now();
    let blurImpl;
    if (wasm) {
      kernels ??= await loadKernels();
      blurImpl = (src, w, h, passes) => kernels.blur(src, w, h, passes).data;
    }
    const t1 = performance.now();
    const out = applyFilters(new Uint8Array(buffer), width, height, filters, blurImpl);
    const kept = out.slice(keepFrom * width * 4, keepTo * width * 4);
    const t2 = performance.now();
    postMessage({ id, type: 'result', buffer: kept.buffer, loadMs: t1 - t0, computeMs: t2 - t1, simd: kernels?.simd ?? false },
      [kept.buffer]);
  } catch (error) {
    postMessage({ id, type: 'error', message: String(error?.message ?? error) });
  }
};
