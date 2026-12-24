// The offline notebook's storage and the files it keeps, without a browser: Node has no IndexedDB
// and no service worker, so each test hands the module the one browser object it reads.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { notes, pageFiles, removeEverything } from '../src/lab/notebook.js';

const PAGE = 'https://example.test/labs/offline-notebook/';
const entry = (name, initiatorType) => ({ name, initiatorType });

test('the page and the files it rendered are kept, not what its scripts asked for', () => {
  const entries = [
    entry('https://example.test/assets/site.css?v=3', 'link'),
    entry('https://example.test/_astro/lab.js', 'script'),
    entry('https://example.test/assets/fonts/geist.woff2', 'css'),
    entry('https://example.test/assets/mark.svg', 'img'),
    entry('https://example.test/api/auth/session', 'fetch'),
    entry('https://example.test/assets/search-index.json', 'xmlhttprequest'),
    entry('https://example.test/api/metrics', 'beacon'),
    entry('https://cdn.example.net/tag.js', 'script'),
  ];
  assert.deepEqual(pageFiles(PAGE + '#notes', entries), [
    PAGE,
    'https://example.test/assets/site.css?v=3',
    'https://example.test/_astro/lab.js',
    'https://example.test/assets/fonts/geist.woff2',
    'https://example.test/assets/mark.svg',
  ]);
});

test('a page that loaded nothing keeps itself', () => {
  assert.deepEqual(pageFiles(PAGE, []), [PAGE]);
});

test('an image a script put on the page is kept, unless the page leaves it out', () => {
  const entries = [
    entry('https://example.test/api/v1/me/picture', 'img'),
    entry('https://example.test/assets/mark.svg', 'img'),
  ];
  assert.deepEqual(pageFiles(PAGE, entries), [PAGE, ...entries.map((e) => e.name)]);
  assert.deepEqual(pageFiles(PAGE, entries, (u) => !new URL(u).pathname.startsWith('/api/')),
    [PAGE, 'https://example.test/assets/mark.svg']);
});

test('asking for the notes does not create the database where the browser says it is not there', async () => {
  let opened = 0;
  globalThis.indexedDB = {
    databases: async () => [{ name: 'another-database', version: 1 }],
    open() { opened++; throw new Error('the database was opened'); },
  };
  try {
    assert.deepEqual(await notes.list(), []);
    assert.equal(opened, 0);
  } finally {
    delete globalThis.indexedDB;
  }
});

test('an open the browser refuses is reported, not taken for an empty notebook', async () => {
  let opened = 0;
  globalThis.indexedDB = {
    databases: async () => { throw new Error('not allowed here'); },
    open() { opened++; throw new Error('opened'); },
  };
  try {
    await assert.rejects(notes.list(), /opened/);
    assert.equal(opened, 1);
  } finally {
    delete globalThis.indexedDB;
  }
});

// A browser that cannot list its databases, as IndexedDB answers an open with no version: a database
// that exists opens as it is, and one that does not starts its first version, which the caller may abort.
function unlisted(exists, { store = true, refuse = null } = {}) {
  const calls = { probes: 0, aborted: 0, closed: 0, reads: 0 };
  globalThis.indexedDB = {
    open(name, version) {
      if (version !== undefined) { calls.reads++; throw new Error('the notes were read'); }
      calls.probes++;
      const r = {};
      queueMicrotask(() => {
        if (refuse) {
          r.error = new DOMException('The browser refused the database', refuse);
          r.onerror?.({ target: r, preventDefault() {} });
          return;
        }
        if (exists) {
          r.result = { objectStoreNames: { contains: (n) => store && n === 'notes' }, close() { calls.closed++; } };
          r.onsuccess?.({ target: r });
          return;
        }
        r.transaction = { abort() { calls.aborted++; } };
        r.onupgradeneeded?.({ target: r });
        r.error = new DOMException('The upgrade was aborted', 'AbortError');
        r.onerror?.({ target: r, preventDefault() {} });
      });
      return r;
    },
  };
  return calls;
}

test('where the browser cannot list its databases, a missing one is asked about and not created', async () => {
  const calls = unlisted(false);
  try {
    assert.deepEqual(await notes.list(), []);
    assert.deepEqual(calls, { probes: 1, aborted: 1, closed: 0, reads: 0 });
  } finally {
    delete globalThis.indexedDB;
  }
});

test('where the browser cannot list its databases, one that exists is read', async () => {
  const calls = unlisted(true);
  try {
    await assert.rejects(notes.list(), /the notes were read/);
    assert.deepEqual(calls, { probes: 1, aborted: 0, closed: 1, reads: 1 });
  } finally {
    delete globalThis.indexedDB;
  }
});

test('where the browser cannot list its databases, a refusal is reported, not taken for no notes', async () => {
  const calls = unlisted(false, { refuse: 'UnknownError' });
  try {
    await assert.rejects(notes.list(), (error) => error.name === 'UnknownError');
    assert.deepEqual(calls, { probes: 1, aborted: 0, closed: 0, reads: 0 });
  } finally {
    delete globalThis.indexedDB;
  }
});

test('a database without the notes store holds no notes, and is not read', async () => {
  const calls = unlisted(true, { store: false });
  try {
    assert.deepEqual(await notes.list(), []);
    assert.deepEqual(calls, { probes: 1, aborted: 0, closed: 1, reads: 0 });
  } finally {
    delete globalThis.indexedDB;
  }
});

// A deletion as IndexedDB answers it: blocked while another connection is open, then a success whose
// oldVersion is the version the database had, 0 for one that did not exist.
async function removing(...events) {
  globalThis.self = {};
  globalThis.indexedDB = {
    deleteDatabase() {
      const r = {};
      events.forEach((event, i) => setTimeout(() => {
        if (event === 'blocked') r.onblocked?.({});
        else r.onsuccess?.({ oldVersion: event });
      }, 5 * (i + 1)));
      return r;
    },
  };
  try {
    const result = await removeEverything('/labs/offline-notebook/');
    return { ...result, settled: await result.settled };
  } finally {
    delete globalThis.indexedDB;
    delete globalThis.self;
  }
}

test('removing everything says a database that was never there is absent', async () => {
  const r = await removing(0);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled], ['absent', true, 'absent']);
});

test('removing everything says a database that was there is deleted', async () => {
  const r = await removing(1);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled], ['deleted', true, 'deleted']);
});

test('a deletion another tab holds up is waiting, and settles once that tab lets go', async () => {
  const r = await removing('blocked', 1);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled], ['waiting', false, 'deleted']);
});
