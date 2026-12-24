// The offline notebook's storage and the files it keeps, without a browser: Node has no IndexedDB
// and no service worker, so each test hands the module the one browser object it reads.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { CACHE_NAME, cached, forgetOldVersions, install, notes, pageFiles, removeEverything } from '../src/lab/notebook.js';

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

test('the page and its worker name the same cache', async () => {
  const worker = await readFile(new URL('../src/offline/sw.js', import.meta.url), 'utf8');
  assert.equal(worker.match(/const CACHE = '([^']+)';/)[1], CACHE_NAME);
});

// IndexedDB as the notebook meets it. `listed` is what indexedDB.databases() answers, or null where the
// browser has no such list. An open with no version opens a database that exists as it is, and starts the
// first version of one that does not, which the caller may abort; an open with a version creates one.
function idb({ listed = null, exists = false, store = true, refuse = null, saved = [] } = {}) {
  const calls = { listed: 0, probes: 0, aborted: 0, created: 0, closed: 0, reads: 0, deletes: [], connections: [] };
  const database = () => {
    const db = {
      objectStoreNames: { contains: (n) => store && n === 'notes' },
      close() { calls.closed++; },
      transaction(name, mode) {
        const tx = {};
        const done = () => setTimeout(() => tx.oncomplete?.());
        tx.objectStore = () => ({
          getAll() { calls.reads++; const r = {}; queueMicrotask(() => { r.result = saved; r.onsuccess?.(); }); return r; },
          get(id) { const r = {}; queueMicrotask(() => { r.result = saved.find((n) => n.id === id); r.onsuccess?.(); done(); }); return r; },
          delete(id) { calls.deletes.push(id); const r = {}; queueMicrotask(() => { r.onsuccess?.(); done(); }); return r; },
        });
        return tx;
      },
    };
    calls.connections.push(db);
    return db;
  };
  globalThis.indexedDB = {
    ...(listed && { databases: async () => { calls.listed++; return listed.map((name) => ({ name, version: 1 })); } }),
    open(name, version) {
      const r = {};
      if (version !== undefined) { calls.created++; throw new Error('the database was created'); }
      calls.probes++;
      queueMicrotask(() => {
        if (refuse) {
          r.error = new DOMException('The browser refused the database', refuse);
          r.onerror?.({ target: r, preventDefault() {} });
          return;
        }
        if (exists) {
          r.result = database();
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

async function using(options, fn) {
  const calls = idb(options);
  try {
    await fn(calls);
  } finally {
    delete globalThis.indexedDB;
  }
}

test('asking for the notes does not open the database where the browser says it is not there', () => using(
  { listed: ['another-database'] }, async (calls) => {
    assert.deepEqual(await notes.read(), { present: false, notes: [] });
    assert.deepEqual(await notes.list(), []);
    assert.equal(calls.probes + calls.created, 0);
  }));

test('a database the browser lists is read by an open that cannot create it', () => using(
  { listed: ['ph7x-offline-notebook'], exists: true, saved: [{ id: 1, text: 'kept' }] }, async (calls) => {
    assert.deepEqual(await notes.read(), { present: true, notes: [{ id: 1, text: 'kept' }] });
    assert.deepEqual([calls.probes, calls.created, calls.reads, calls.closed], [1, 0, 1, 1]);
  }));

test('in turn, the notes are asked for by an open, which waits behind what other tabs asked first', () => using(
  { listed: [], exists: true, saved: [{ id: 7, text: 'from another tab' }] }, async (calls) => {
    // The list says no database: an open queued behind a deletion was making one again as it ended.
    assert.deepEqual(await notes.read({ inTurn: true }), { present: true, notes: [{ id: 7, text: 'from another tab' }] });
    assert.deepEqual([calls.listed, calls.probes, calls.created], [0, 1, 0]);
  }));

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

test('where the browser cannot list its databases, a missing one is asked about and not created', () => using(
  {}, async (calls) => {
    assert.deepEqual(await notes.read(), { present: false, notes: [] });
    assert.deepEqual([calls.probes, calls.aborted, calls.created, calls.reads], [1, 1, 0, 0]);
  }));

test('where the browser cannot list its databases, one that exists is read', () => using(
  { exists: true, saved: [{ id: 2, text: 'here' }] }, async (calls) => {
    assert.deepEqual(await notes.list(), [{ id: 2, text: 'here' }]);
    assert.deepEqual([calls.probes, calls.aborted, calls.created, calls.reads, calls.closed], [1, 0, 0, 1, 1]);
  }));

test('where the browser cannot list its databases, a refusal is reported, not taken for no notes', () => using(
  { refuse: 'UnknownError' }, async (calls) => {
    await assert.rejects(notes.list(), (error) => error.name === 'UnknownError');
    assert.deepEqual([calls.probes, calls.aborted, calls.created], [1, 0, 0]);
  }));

test('a database without the notes store holds no notes, and is not read', () => using(
  { exists: true, store: false }, async (calls) => {
    assert.deepEqual(await notes.read(), { present: false, notes: [] });
    assert.deepEqual([calls.probes, calls.reads, calls.closed], [1, 0, 1]);
  }));

const SHOWN = { id: 3, text: 'groceries', created: '2026-12-24T10:00:00.000Z' };

test('deleting a note from a database another tab removed does not create it again', () => using(
  {}, async (calls) => {
    assert.equal(await notes.remove(SHOWN), 'absent');
    assert.deepEqual([calls.probes, calls.aborted, calls.created, calls.deletes.length], [1, 1, 0, 0]);
  }));

test('a note is deleted from the database that holds it', () => using(
  { exists: true, saved: [SHOWN] }, async (calls) => {
    assert.equal(await notes.remove(SHOWN), 'deleted');
    assert.deepEqual([calls.created, calls.deletes, calls.closed], [0, [3], 1]);
  }));

test('a note another tab saved under the same id, after removing the notebook, is not deleted for the one shown', () => using(
  // A database made again numbers its notes from 1 again: the id the page shows now names that tab's note.
  { exists: true, saved: [{ id: 3, text: 'passport', created: '2026-12-24T11:30:00.000Z' }] }, async (calls) => {
    assert.equal(await notes.remove(SHOWN), 'changed');
    assert.deepEqual([calls.created, calls.deletes, calls.closed], [0, [], 1]);
  }));

test('every connection the notebook opens lets go when another tab deletes the database', () => using(
  { exists: true, saved: [SHOWN] }, async (calls) => {
    await notes.read();
    await notes.remove(SHOWN);
    assert.equal(calls.connections.length, 2);
    const closed = calls.closed;
    for (const db of calls.connections) db.onversionchange?.({});
    assert.equal(calls.closed, closed + 2, 'a connection holds up a deletion another tab asked for');
  }));

// CacheStorage as the page meets it: a name opens a cache, creating it, and a match given a cacheName never
// does. `opened` counts every open.
function cacheStorage(names) {
  const made = [];
  const counts = { opened: 0 };
  const store = new Map(names.map((name) => [name, new Map()]));
  globalThis.self = {
    caches: {
      async has(name) { return store.has(name); },
      async open(name) { counts.opened++; if (!store.has(name)) { made.push(name); store.set(name, new Map()); } return cache(store.get(name)); },
      async keys() { return [...store.keys()]; },
      async delete(name) { return store.delete(name); },
      async match(r, { cacheName, ignoreSearch } = {}) { return store.has(cacheName) ? cache(store.get(cacheName)).match(r, { ignoreSearch }) : undefined; },
    },
  };
  globalThis.caches = globalThis.self.caches;
  return { store, made, counts };
}
function cache(entries) {
  return {
    async keys() { return [...entries.keys()].map((url) => ({ url })); },
    async match(r, { ignoreSearch = false } = {}) {
      const url = typeof r === 'string' ? r : r.url;
      const hit = entries.get(url) ?? (ignoreSearch ? [...entries].find(([u]) => u.split('?')[0] === url.split('?')[0])?.[1] : undefined);
      return hit && { blob: async () => ({ size: hit.length }), json: async () => JSON.parse(hit) };
    },
  };
}
const LIST = 'https://ph7x.invalid/kept-urls';
function dropCaches() {
  delete globalThis.self;
  delete globalThis.caches;
}

test('what the cache holds is counted without creating it', async () => {
  const { made } = cacheStorage([]);
  globalThis.location = new URL(PAGE);
  try {
    assert.deepEqual(await cached(PAGE), { entries: 0, bytes: 0, page: false });
    assert.deepEqual(made, []);
  } finally {
    dropCaches();
    delete globalThis.location;
  }
});

test('the count is of the site\'s files, the page among them, and leaves out the worker\'s list', async () => {
  const { store, counts } = cacheStorage([CACHE_NAME]);
  const files = [PAGE + '?v=2', 'https://example.test/assets/site.css'];
  store.get(CACHE_NAME).set(files[0], 'page').set(files[1], 'css!').set(LIST, JSON.stringify(files));
  globalThis.location = new URL(PAGE);
  try {
    assert.deepEqual(await cached(PAGE), { entries: 2, bytes: 8, page: true });
    // Asking whether the cache is there and then opening it made an empty one again when another tab removed
    // it in between: the count opens no cache.
    assert.equal(counts.opened, 0);
  } finally {
    dropCaches();
    delete globalThis.location;
  }
});

test('with no registration left, an older version\'s cache is deleted, and no other cache is', async () => {
  const { store } = cacheStorage(['ph7x-offline-notebook-v1', CACHE_NAME, 'ph7x-offline-notebook-v3', 'another-feature']);
  try {
    assert.equal(await forgetOldVersions(), 1);
    // A later version's cache is not this page's to delete.
    assert.deepEqual([...store.keys()], [CACHE_NAME, 'ph7x-offline-notebook-v3', 'another-feature']);
  } finally {
    dropCaches();
  }
});

test('a worker that fails to install is reported, not waited for', async () => {
  const worker = { state: 'installing', listeners: [], addEventListener(type, fn) { this.listeners.push(fn); } };
  // Node has a navigator of its own, without service workers, defined as a getter.
  const own = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  Object.defineProperty(globalThis, 'navigator', { configurable: true, writable: true,
    value: { serviceWorker: { register: async () => ({ installing: worker }) } } });
  try {
    const pending = install('/labs/offline-notebook/sw.js', '/labs/offline-notebook/');
    await new Promise((resolve) => setTimeout(resolve, 5));
    worker.state = 'redundant';
    worker.listeners.forEach((fn) => fn());
    await assert.rejects(pending, /did not install/);
  } finally {
    if (own) Object.defineProperty(globalThis, 'navigator', own);
    else delete globalThis.navigator;
  }
});

// A deletion as IndexedDB answers it: blocked while another connection is open, then a success whose
// oldVersion is the version the database had, 0 for one that did not exist.
async function removing(events, names = [], { at = (i) => 5 * (i + 1), patience } = {}) {
  const { store } = cacheStorage(names);
  let asked = 0;
  globalThis.indexedDB = {
    deleteDatabase() {
      asked++;
      const r = {};
      events.forEach((event, i) => setTimeout(() => {
        if (event === 'blocked') r.onblocked?.({});
        else if (event === 'error') r.onerror?.({});
        else r.onsuccess?.({ oldVersion: event });
      }, at(i)));
      return r;
    },
  };
  try {
    const result = await removeEverything('/labs/offline-notebook/', { patience });
    return { ...result, settled: await result.settled, asked, left: [...store.keys()] };
  } finally {
    delete globalThis.indexedDB;
    dropCaches();
  }
}

test('removing everything says a database that was never there is absent', async () => {
  const r = await removing([0]);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled, r.cacheDeleted], ['absent', true, 'absent', false]);
});

test('removing everything says a database that was there is deleted', async () => {
  const r = await removing([1]);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled], ['deleted', true, 'deleted']);
});

test('a deletion another tab holds up is waiting, and settles once that tab lets go, asked for once', async () => {
  const r = await removing(['blocked', 1]);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled, r.asked], ['waiting', false, 'deleted', 1]);
});

test('a deletion queued behind another tab\'s gets no answer, and is waiting until it has one', async () => {
  // The browser answers a deletion only once the requests before it have been, and another tab's deletion may be
  // waiting itself: nothing came, blocked included, and nothing was said (review, 2026-12-24).
  const r = await removing([0], [], { at: () => 60, patience: 20 });
  assert.deepEqual([r.database, r.databaseDeleted, r.settled, r.asked], ['waiting', false, 'absent', 1]);
});

test('a deletion the browser does not carry out is failed', async () => {
  const r = await removing(['error']);
  assert.deepEqual([r.database, r.databaseDeleted, r.settled], ['failed', false, 'failed']);
});

test('a deletion the browser refuses outright is failed, and the cache is removed all the same', async () => {
  cacheStorage(['ph7x-offline-notebook-v2']);
  globalThis.indexedDB = { deleteDatabase() { throw new DOMException('The operation is insecure.', 'SecurityError'); } };
  try {
    const r = await removeEverything('/labs/offline-notebook/');
    assert.deepEqual([r.cacheDeleted, r.database, await r.settled], [true, 'failed', 'failed']);
  } finally {
    delete globalThis.indexedDB;
    dropCaches();
  }
});

test('removing everything deletes every cache the notebook made, an older version\'s too, and no other', async () => {
  const r = await removing([1], ['ph7x-offline-notebook-v1', CACHE_NAME, 'another-feature']);
  assert.deepEqual([r.cacheDeleted, r.left], [true, ['another-feature']]);
});

test('removing everything while a worker activates deletes the cache it makes, once it has activated', async () => {
  // A worker that was activating carried an older version's files into its cache after the removal deleted the
  // caches, and the cache the reader removed was there again (review, 2026-12-24).
  const { store } = cacheStorage(['ph7x-offline-notebook-v1']);
  const worker = { state: 'activating', listeners: [], addEventListener(type, fn) { this.listeners.push(fn); } };
  setTimeout(() => {
    store.delete('ph7x-offline-notebook-v1');
    store.set(CACHE_NAME, new Map([[PAGE, 'page']]));
    worker.state = 'activated';
    worker.listeners.forEach((fn) => fn());
  }, 20);
  const own = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  Object.defineProperty(globalThis, 'navigator', { configurable: true, writable: true,
    value: { serviceWorker: { getRegistration: async () => ({ active: worker, unregister: async () => true }) } } });
  globalThis.indexedDB = { deleteDatabase() { const r = {}; setTimeout(() => r.onsuccess?.({ oldVersion: 1 })); return r; } };
  try {
    const r = await removeEverything('/labs/offline-notebook/');
    // Looked at once the activation is over: the cache it made is gone too.
    await new Promise((resolve) => setTimeout(resolve, 40));
    assert.deepEqual([r.unregistered, r.cacheDeleted, r.database, worker.state, [...store.keys()]], [true, true, 'deleted', 'activated', []]);
  } finally {
    if (own) Object.defineProperty(globalThis, 'navigator', own);
    else delete globalThis.navigator;
    delete globalThis.indexedDB;
    dropCaches();
  }
});
