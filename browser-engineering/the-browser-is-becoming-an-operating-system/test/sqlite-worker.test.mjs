// The SQLite worker needs a browser's origin private file system, which Node does not have: what is held
// here is what it asks of the library when it opens its pool, and that the library installed reads it.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

test('a pool this tab cannot open, because another tab holds it, is left as it is', async () => {
  const worker = await readFile(new URL('../src/workers/sqlite.worker.js', import.meta.url), 'utf8');
  // By default the library answers a pool it cannot open by deleting its files, which another tab may be using.
  assert.match(worker, /installOpfsSAHPoolVfs\(\{[^}]*\bpreserveOnInitFailure: true\b[^}]*\}\)/);
  // A version of the library that does not know the option drops it without a word: this one declares it.
  const types = await readFile(new URL('../node_modules/@sqlite.org/sqlite-wasm/dist/index.d.mts', import.meta.url), 'utf8');
  assert.match(types, /\bpreserveOnInitFailure\?: boolean;/);
});
