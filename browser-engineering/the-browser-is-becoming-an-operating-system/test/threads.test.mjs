// threads.wasm over one shared memory, driven by real threads: the counts the
// threads report must add up to the published value, and every chunk must be
// claimed exactly once.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { Worker } from 'node:worker_threads';
import { KNOWN_COUNTS } from '../src/kernels/primes.js';

const module = await WebAssembly.compile(readFileSync(new URL('../src/wasm/threads.wasm', import.meta.url)));

const THREAD = `
  const { parentPort, workerData } = require('node:worker_threads');
  const { module, memory, chunk, limit } = workerData;
  WebAssembly.instantiate(module, { env: { memory } })
    .then((instance) => parentPort.postMessage(instance.exports.work(chunk, limit)));
`;

async function run(threads, limit, chunk) {
  const memory = new WebAssembly.Memory({ initial: 1, maximum: 1, shared: true });
  const counters = new Int32Array(memory.buffer, 0, 3);
  const mine = await Promise.all(Array.from({ length: threads }, () => new Promise((resolve, reject) => {
    const worker = new Worker(THREAD, { eval: true, workerData: { module, memory, chunk, limit } });
    worker.once('message', (value) => { resolve(value); worker.terminate(); });
    worker.once('error', reject);
  })));
  return { mine, total: Atomics.load(counters, 1), finished: Atomics.load(counters, 2) };
}

test('the module refuses a memory that is not shared', async () => {
  await assert.rejects(WebAssembly.instantiate(module, { env: { memory: new WebAssembly.Memory({ initial: 1, maximum: 1 }) } }));
});

test('one thread alone claims every chunk', async () => {
  const { mine, total, finished } = await run(1, 100000, 7000);
  assert.equal(total, 9592);
  assert.deepEqual(mine, [9592]);
  assert.equal(finished, Math.ceil(100000 / 7000));
});

test('four threads share the range and agree with the published count', async () => {
  const limit = 2_000_000;
  const chunk = 50000;
  const { mine, total, finished } = await run(4, limit, chunk);
  assert.equal(total, KNOWN_COUNTS[limit]);
  assert.equal(mine.reduce((a, b) => a + b, 0), total, 'what each thread reports adds up to the shared total');
  assert.equal(finished, limit / chunk, 'every chunk finished exactly once');
});
