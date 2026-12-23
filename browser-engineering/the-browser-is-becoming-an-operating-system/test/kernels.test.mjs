// Every implementation of each kernel must produce the same answer, and the
// answer must be right by a method that shares no code with the kernels.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { countPrimes, KNOWN_COUNTS, chunks } from '../src/kernels/primes.js';
import { applyFilters, blur, blurPaddedLiteral, edges, fnv1a, WEIGHTS, flip, grayscale, padImage, rotate, sharpen, stripRange, syntheticImage } from '../src/kernels/image.js';
import { loadKernels } from '../src/wasm/load.js';
import { FEATURE_MODULES } from '../src/wasm/features.js';

const bytes = readFileSync(new URL('../src/wasm/kernels.wasm', import.meta.url));
const kernels = await loadKernels(bytes);

/** An independent count: the sieve of Eratosthenes. */
function sieve(limit) {
  const composite = new Uint8Array(limit);
  let count = 0;
  for (let n = 2; n < limit; n++) {
    if (composite[n]) continue;
    count++;
    for (let m = n * n; m < limit; m += n) composite[m] = 1;
  }
  return count;
}

test('JavaScript trial division agrees with a sieve and with the published values', () => {
  for (const limit of [0, 1, 2, 3, 4, 5, 100, 7919, 100000]) assert.equal(countPrimes(0, limit), sieve(limit), `limit ${limit}`);
  for (const [limit, expected] of Object.entries(KNOWN_COUNTS).slice(0, 3)) assert.equal(sieve(Number(limit)), expected);
});

test('WebAssembly counts the same primes as JavaScript, whole and in chunks', () => {
  for (const [from, to] of [[0, 10], [0, 1000], [999000, 1001000], [2, 3], [3, 4], [1, 2]]) {
    assert.equal(kernels.countPrimes(from, to), countPrimes(from, to), `[${from}, ${to})`);
  }
  const limit = 2000000;
  const parts = chunks(limit, 250000).reduce((n, [a, b]) => n + kernels.countPrimes(a, b), 0);
  assert.equal(parts, KNOWN_COUNTS[limit]);
});

test('padding replicates the edges', () => {
  const img = syntheticImage(3, 2, 7);
  const padded = padImage(img, 3, 2);
  const at = (buf, w, x, y) => Array.from(buf.subarray((y * w + x) * 4, (y * w + x) * 4 + 4));
  assert.deepEqual(at(padded, 7, 0, 0), at(img, 3, 0, 0));
  assert.deepEqual(at(padded, 7, 6, 5), at(img, 3, 2, 1));
  assert.deepEqual(at(padded, 7, 3, 3), at(img, 3, 1, 1));
});

test('a blur of a flat image is the same flat image', () => {
  const flat = new Uint8Array(9 * 7 * 4).fill(200);
  assert.deepEqual(blur(flat, 9, 7, 3), flat);
  assert.deepEqual(kernels.blur(flat, 9, 7, 3, { simd: false }).data, flat);
});

test('JavaScript, scalar WebAssembly and SIMD WebAssembly produce identical bytes', () => {
  // Widths that are and are not multiples of four exercise the SIMD tail.
  for (const [w, h, passes] of [[1, 1, 1], [3, 5, 2], [4, 4, 1], [17, 9, 3], [64, 48, 2], [129, 33, 1]]) {
    const src = syntheticImage(w, h, w * 31 + h);
    const reference = fnv1a(blur(src, w, h, passes));
    assert.equal(fnv1a(kernels.blur(src, w, h, passes, { simd: false }).data), reference, `scalar ${w}x${h}`);
    assert.equal(fnv1a(kernels.blur(src, w, h, passes, { simd: true }).data), reference, `simd ${w}x${h}`);
  }
});

test('the literal control produces the same bytes as the restructured blur', () => {
  for (const [w, h] of [[1, 1], [17, 9], [64, 48]]) {
    const src = syntheticImage(w, h, 5);
    assert.equal(fnv1a(blur(src, w, h, 3, blurPaddedLiteral)), fnv1a(blur(src, w, h, 3)), `${w}x${h}`);
  }
});

test('the WebAssembly weight table is the JavaScript one', () => {
  assert.equal(WEIGHTS.reduce((a, b) => a + b, 0), 256);
  assert.deepEqual([...new Uint8Array(kernels.memory.buffer, 0, 25)], WEIGHTS);
});

test('the blur matches a direct evaluation of the weighted sum', () => {
  const w = 6, h = 5, src = syntheticImage(w, h, 3);
  const b = [1, 4, 6, 4, 1];
  const clamp = (v, n) => Math.min(n - 1, Math.max(0, v));
  const out = blur(src, w, h, 1);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) for (let c = 0; c < 4; c++) {
    let s = 0;
    for (let ky = 0; ky < 5; ky++) for (let kx = 0; kx < 5; kx++) {
      s += src[(clamp(y + ky - 2, h) * w + clamp(x + kx - 2, w)) * 4 + c] * b[ky] * b[kx];
    }
    assert.equal(out[(y * w + x) * 4 + c], Math.floor((s + 128) / 256));
  }
});

test('the reference hashes are stable', () => {
  // The browsers' results are checked against these; a kernel change must change them on purpose.
  const src = syntheticImage(512, 512, 1);
  assert.equal(fnv1a(src), 'd878b035');
  assert.equal(fnv1a(blur(src, 512, 512, 4)), 'e3cac317');
});

test('filters applied strip by strip equal the filters applied to the whole image', () => {
  const w = 37, h = 41, src = syntheticImage(w, h, 11);
  const filters = [{ name: 'grayscale' }, { name: 'blur', passes: 2 }, { name: 'sharpen' }, { name: 'edges' }];
  const whole = applyFilters(src, w, h, filters);
  const out = new Uint8Array(src.length);
  for (const [y0, y1] of [[0, 7], [7, 20], [20, 21], [21, 41]]) {
    const { from, to } = stripRange(h, y0, y1, filters);
    const strip = applyFilters(src.subarray(from * w * 4, to * w * 4), w, to - from, filters);
    out.set(strip.subarray((y0 - from) * w * 4, (y1 - from) * w * 4), y0 * w * 4);
  }
  assert.equal(fnv1a(out), fnv1a(whole));
});

test('transforms are permutations and invert as expected', () => {
  const w = 5, h = 3, src = syntheticImage(w, h, 5);
  const r = rotate(src, w, h, true);
  assert.equal(r.width, 3);
  assert.equal(r.height, 5);
  assert.deepEqual(rotate(r.data, r.width, r.height, false).data, src);
  assert.deepEqual(flip(flip(src, w, h, true), w, h, true), src);
  assert.deepEqual(flip(flip(src, w, h, false), w, h, false), src);
  assert.notDeepEqual(grayscale(src, w, h), src);
  assert.equal(sharpen(src, w, h).length, src.length);
  assert.equal(edges(new Uint8Array(w * h * 4).fill(90), w, h).filter((v, i) => i % 4 !== 3 && v !== 0).length, 0);
});

test('every feature module is valid WebAssembly for the engine that runs these tests', () => {
  for (const [name, module] of Object.entries(FEATURE_MODULES)) assert.equal(WebAssembly.validate(module), true, name);
});

test('a corrupted feature module is rejected, so validate() discriminates', () => {
  const broken = FEATURE_MODULES.simd.slice();
  broken[broken.length - 3] = 0xff;
  assert.equal(WebAssembly.validate(broken), false);
});
