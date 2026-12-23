/**
 * Integer image kernels on RGBA bytes, written so that every implementation
 * (this file, the scalar and SIMD WebAssembly in src/wasm/kernels.wat and the
 * WGSL shader in src/gpu/blur.js) produces the same bytes for the same input.
 *
 * The blur is a 5 x 5 binomial filter, weights [1 4 6 4 1] x [1 4 6 4 1],
 * which sum to 256. Each output channel is (sum + 128) >> 8, so the largest
 * intermediate is 255 * 256 + 128 = 65408 and fits in an unsigned 16-bit
 * lane. Edges are clamped: the pixel outside the image is the nearest one
 * inside it.
 */

export const BINOMIAL = Object.freeze([1, 4, 6, 4, 1]);

/**
 * A deterministic test image: gradients, rings and xorshift noise. Integer
 * arithmetic only (division is correctly rounded everywhere; Math.hypot is
 * not), so every engine generates the same bytes.
 */
export function syntheticImage(width, height, seed = 0x9e3779b9) {
  const out = new Uint8Array(width * height * 4);
  let s = seed >>> 0 || 1;
  const cx = width >> 1, cy = height >> 1;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      s ^= s << 13; s >>>= 0;
      s ^= s >>> 17;
      s ^= s << 5; s >>>= 0;
      const ring = (((x - cx) * (x - cx) + (y - cy) * (y - cy)) >>> 8) & 63;
      const i = (y * width + x) * 4;
      out[i] = (x * 255 / Math.max(1, width - 1) + (s & 31)) & 255;
      out[i + 1] = (y * 255 / Math.max(1, height - 1) + ((s >>> 8) & 31)) & 255;
      out[i + 2] = (ring * 4 + ((s >>> 16) & 15)) & 255;
      out[i + 3] = 255;
    }
  }
  return out;
}

/** Copy an image into a buffer two pixels larger on every side, replicating its edges. */
export function padImage(src, width, height, out = new Uint8Array((width + 4) * (height + 4) * 4)) {
  const pw = width + 4;
  for (let y = 0; y < height + 4; y++) {
    const sy = y < 2 ? 0 : y >= height + 2 ? height - 1 : y - 2;
    for (let x = 0; x < pw; x++) {
      const sx = x < 2 ? 0 : x >= width + 2 ? width - 1 : x - 2;
      const s = (sy * width + sx) * 4, d = (y * pw + x) * 4;
      out[d] = src[s]; out[d + 1] = src[s + 1]; out[d + 2] = src[s + 2]; out[d + 3] = src[s + 3];
    }
  }
  return out;
}

/** The 25 weights of the 5 x 5 binomial kernel, row by row; they sum to 256. */
export const WEIGHTS = Object.freeze(Array.from({ length: 25 }, (_, k) => BINOMIAL[Math.floor(k / 5)] * BINOMIAL[k % 5]));
const W = Int32Array.from(WEIGHTS);

/**
 * One blur pass over a padded image. The loops match `blur_pixels` in
 * src/wasm/kernels.wat: a running pointer into the padded rows and the 25
 * weights read in order.
 */
export function blurPadded(padded, width, height, out) {
  const stride = (width + 4) * 4;
  for (let y = 0; y < height; y++) {
    let o = y * width * 4;
    let base = y * stride;
    for (let x = 0; x < width; x++, o += 4, base += 4) {
      let s0 = 0, s1 = 0, s2 = 0, s3 = 0, k = 0;
      for (let ky = 0, row = base; ky < 5; ky++, row += stride) {
        for (let p = row, end = row + 20; p < end; p += 4) {
          const w = W[k++];
          s0 += padded[p] * w;
          s1 += padded[p + 1] * w;
          s2 += padded[p + 2] * w;
          s3 += padded[p + 3] * w;
        }
      }
      out[o] = (s0 + 128) >> 8;
      out[o + 1] = (s1 + 128) >> 8;
      out[o + 2] = (s2 + 128) >> 8;
      out[o + 3] = (s3 + 128) >> 8;
    }
  }
  return out;
}

/**
 * The first JavaScript version: a literal transcription of an earlier
 * WebAssembly loop, recomputing every index and weight inside the innermost
 * loop. Same arithmetic, same bytes, about 2.6 times slower in V8 than
 * blurPadded. Kept as a measured control: the shape of the code a JIT is
 * given matters as much as the language it is written in.
 */
export function blurPaddedLiteral(padded, width, height, out) {
  const pw = width + 4;
  const b = BINOMIAL;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let s0 = 0, s1 = 0, s2 = 0, s3 = 0;
      for (let ky = 0; ky < 5; ky++) {
        const row = ((y + ky) * pw + x) * 4;
        const wy = b[ky];
        for (let kx = 0; kx < 5; kx++) {
          const w = wy * b[kx];
          const p = row + kx * 4;
          s0 += padded[p] * w;
          s1 += padded[p + 1] * w;
          s2 += padded[p + 2] * w;
          s3 += padded[p + 3] * w;
        }
      }
      const o = (y * width + x) * 4;
      out[o] = (s0 + 128) >> 8;
      out[o + 1] = (s1 + 128) >> 8;
      out[o + 2] = (s2 + 128) >> 8;
      out[o + 3] = (s3 + 128) >> 8;
    }
  }
  return out;
}

/**
 * `passes` blur passes. Returns a new buffer; the input is not modified.
 * One padded buffer and two outputs are allocated and reused, as the
 * WebAssembly path reuses its linear memory. `pass` selects the loop
 * (blurPaddedLiteral for the control).
 */
export function blur(src, width, height, passes = 1, pass = blurPadded) {
  if (passes < 1) return src.slice();
  const padded = new Uint8Array((width + 4) * (height + 4) * 4);
  const a = new Uint8Array(width * height * 4);
  const b = passes > 1 ? new Uint8Array(width * height * 4) : null;
  let input = src, out = a;
  for (let i = 0; i < passes; i++) {
    padImage(input, width, height, padded);
    pass(padded, width, height, out);
    input = out;
    out = out === a ? b : a;
  }
  return input;
}

/** Rec. 601 luma in integers, written to all three colour channels; alpha is kept. */
export function grayscale(src, width, height) {
  const out = new Uint8Array(src.length);
  for (let i = 0; i < width * height * 4; i += 4) {
    const l = (77 * src[i] + 150 * src[i + 1] + 29 * src[i + 2] + 128) >> 8;
    out[i] = out[i + 1] = out[i + 2] = l;
    out[i + 3] = src[i + 3];
  }
  return out;
}

/** Unsharp mask: 2 * original - blurred, clamped; alpha is kept. */
export function sharpen(src, width, height) {
  const soft = blur(src, width, height, 1);
  const out = new Uint8Array(src.length);
  for (let i = 0; i < src.length; i += 4) {
    for (let c = 0; c < 3; c++) {
      const v = 2 * src[i + c] - soft[i + c];
      out[i + c] = v < 0 ? 0 : v > 255 ? 255 : v;
    }
    out[i + 3] = src[i + 3];
  }
  return out;
}

/** Sobel gradient magnitude on luma, (|gx| + |gy|) / 4 clamped to 255; alpha is kept. */
export function edges(src, width, height) {
  const luma = new Int32Array(width * height);
  for (let i = 0, p = 0; p < luma.length; i += 4, p++) luma[p] = (77 * src[i] + 150 * src[i + 1] + 29 * src[i + 2] + 128) >> 8;
  const at = (x, y) => luma[(y < 0 ? 0 : y >= height ? height - 1 : y) * width + (x < 0 ? 0 : x >= width ? width - 1 : x)];
  const out = new Uint8Array(src.length);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const gx = at(x + 1, y - 1) + 2 * at(x + 1, y) + at(x + 1, y + 1) - at(x - 1, y - 1) - 2 * at(x - 1, y) - at(x - 1, y + 1);
      const gy = at(x - 1, y + 1) + 2 * at(x, y + 1) + at(x + 1, y + 1) - at(x - 1, y - 1) - 2 * at(x, y - 1) - at(x + 1, y - 1);
      const m = (Math.abs(gx) + Math.abs(gy)) >> 2;
      const o = (y * width + x) * 4;
      out[o] = out[o + 1] = out[o + 2] = m > 255 ? 255 : m;
      out[o + 3] = src[o + 3];
    }
  }
  return out;
}

/** Rotate by a quarter turn. `clockwise` false turns the other way. Returns {data, width, height}. */
export function rotate(src, width, height, clockwise = true) {
  const out = new Uint8Array(src.length);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const nx = clockwise ? height - 1 - y : y;
      const ny = clockwise ? x : width - 1 - x;
      const s = (y * width + x) * 4, d = (ny * height + nx) * 4;
      out[d] = src[s]; out[d + 1] = src[s + 1]; out[d + 2] = src[s + 2]; out[d + 3] = src[s + 3];
    }
  }
  return { data: out, width: height, height: width };
}

/** Mirror horizontally (`horizontal` true) or vertically. */
export function flip(src, width, height, horizontal = true) {
  const out = new Uint8Array(src.length);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const sx = horizontal ? width - 1 - x : x, sy = horizontal ? y : height - 1 - y;
      const s = (sy * width + sx) * 4, d = (y * width + x) * 4;
      out[d] = src[s]; out[d + 1] = src[s + 1]; out[d + 2] = src[s + 2]; out[d + 3] = src[s + 3];
    }
  }
  return out;
}

/** The rows of context each filter needs on each side of a strip. */
export const HALO = Object.freeze({ grayscale: 0, blur: 2, sharpen: 2, edges: 1 });

/**
 * Apply filters to rows [y0, y1) using only rows [y0 - halo, y1 + halo).
 * Rows near an internal strip edge are wrong after each filter, but never
 * further in than the halo, so the rows kept are the rows the whole image
 * would have produced. test/kernels.test.mjs proves the equality.
 */
export function stripRange(height, y0, y1, filters) {
  const halo = filters.reduce((n, f) => n + HALO[f.name] * (f.passes ?? 1), 0);
  return { from: Math.max(0, y0 - halo), to: Math.min(height, y1 + halo), halo };
}

/** Run a filter list over an image. `blurImpl` lets a caller substitute a WebAssembly blur. */
export function applyFilters(src, width, height, filters, blurImpl = blur) {
  let data = src;
  for (const f of filters) {
    if (f.name === 'grayscale') data = grayscale(data, width, height);
    else if (f.name === 'blur') data = blurImpl(data, width, height, f.passes ?? 1);
    else if (f.name === 'sharpen') data = sharpen(data, width, height);
    else if (f.name === 'edges') data = edges(data, width, height);
    else throw new Error('Unknown filter ' + f.name);
  }
  return data === src ? src.slice() : data;
}

/** FNV-1a, 32 bits, as eight hexadecimal digits: enough to show two outputs are the same bytes. */
export function fnv1a(bytes) {
  let h = 0x811c9dc5;
  for (let i = 0; i < bytes.length; i++) {
    h ^= bytes[i];
    h = Math.imul(h, 0x01000193);
  }
  return (h >>> 0).toString(16).padStart(8, '0');
}
