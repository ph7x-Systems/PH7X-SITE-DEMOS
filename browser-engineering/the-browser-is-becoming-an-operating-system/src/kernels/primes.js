/**
 * Count the primes in [from, to) by trial division with odd divisors.
 *
 * Deliberately naive: the work is integer division and a branch per divisor,
 * which is the same instruction mix in JavaScript and in the WebAssembly
 * version (src/wasm/kernels.wat, `count_primes`). Both stop at the first
 * divisor, so the two produce the same count for the same range.
 */
export function countPrimes(from, to) {
  let count = 0;
  for (let n = from < 2 ? 2 : from; n < to; n++) {
    if (n < 4) { count++; continue; }
    if ((n & 1) === 0) continue;
    let prime = 1;
    for (let d = 3; d * d <= n; d += 2) {
      if (n % d === 0) { prime = 0; break; }
    }
    count += prime;
  }
  return count;
}

/** The prime-counting function for the sizes the laboratories offer. */
export const KNOWN_COUNTS = Object.freeze({
  1000000: 78498,
  2000000: 148933,
  5000000: 348513,
  10000000: 664579,
  20000000: 1270607,
});

/** Split [0, limit) into chunks of `size` numbers for progress and cancellation. */
export function chunks(limit, size) {
  const out = [];
  for (let from = 0; from < limit; from += size) out.push([from, Math.min(limit, from + size)]);
  return out;
}
