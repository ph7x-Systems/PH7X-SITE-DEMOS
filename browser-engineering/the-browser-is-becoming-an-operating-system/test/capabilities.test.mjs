// The capability inspector's own arithmetic, without a browser: the checks themselves need one.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { size } from '../src/capabilities.js';

test('a storage amount is written in the binary unit it is counted in', () => {
  assert.deepEqual([0, 512, 34567, 5 * 1048576, 1073741824 * 2.5, 1073741824 * 279.4].map(size),
    ['0 bytes', '512 bytes', '34 KiB', '5.0 MiB', '2.5 GiB', '279 GiB']);
});
