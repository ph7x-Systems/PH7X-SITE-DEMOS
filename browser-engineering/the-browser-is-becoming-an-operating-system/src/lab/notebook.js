/**
 * The offline notebook's storage and its service worker, without any UI.
 *
 * Notes live in IndexedDB on this device. The service worker keeps a copy of
 * the notebook page and the files it rendered, so the page opens with no
 * network. `removeEverything()` undoes all of it: the registration, the cache
 * and the database.
 */
const DB_NAME = 'ph7x-offline-notebook';
const STORE = 'notes';
/** This version's cache. The first, `-v1`, kept what the page's scripts fetched as well, a session
 *  check's answer among them: src/offline/sw.js carries what it may keep into this one and deletes it. */
export const CACHE_NAME = 'ph7x-offline-notebook-v2';
const CACHE_PREFIX = 'ph7x-offline-notebook-';
/** The worker's list of the files it keeps, an entry of its cache on no origin of the site (src/offline/sw.js). */
const LIST = 'https://ph7x.invalid/kept-urls';
/** A cache an older version of the notebook made: never this version's, and never a later one's. */
const older = (name) => {
  const version = /^ph7x-offline-notebook-v(\d+)$/.exec(name);
  return Boolean(version) && Number(version[1]) < Number(CACHE_NAME.slice(CACHE_PREFIX.length + 1));
};
export const MAX_NOTE = 2000;
export const MAX_NOTES = 200;

function request(r) {
  return new Promise((resolve, reject) => { r.onsuccess = () => resolve(r.result); r.onerror = () => reject(r.error); });
}

/** A deletion another tab of the site asks for waits for every open connection: each one lets go. */
function letGo(db) {
  db.onversionchange = () => db.close();
  return db;
}

/** Open the database to write, creating it at its first version when it is not there: only saving a note does. */
function openDb() {
  const r = indexedDB.open(DB_NAME, 1);
  r.onupgradeneeded = () => r.result.createObjectStore(STORE, { keyPath: 'id', autoIncrement: true });
  return request(r).then(letGo);
}

/**
 * Open the database only if it is there, because opening one creates it. An open with no version opens a
 * database that exists as it is, and starts creating one that does not at its first version; that
 * creation is aborted, and an aborted first version leaves no database (observed in Chrome, Firefox and
 * WebKit). The error the abort raises means there is none, and resolves null; any other is the browser
 * refusing, which is reported rather than read as an empty notebook. Such an open waits its turn behind
 * the requests other tabs made before it, a deletion included.
 */
function openExisting() {
  return new Promise((resolve, reject) => {
    const r = indexedDB.open(DB_NAME);
    r.onupgradeneeded = () => r.transaction?.abort();
    r.onsuccess = () => resolve(letGo(r.result));
    r.onerror = (e) => {
      if (r.error?.name !== 'AbortError') return reject(r.error);
      e.preventDefault?.();
      resolve(null);
    };
  });
}

/** Run `fn` on the notes store of an open database in one read-write transaction, then close it. */
async function change(db, fn) {
  try {
    const tx = db.transaction(STORE, 'readwrite');
    const result = await fn(tx.objectStore(STORE));
    await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onerror = () => reject(tx.error); tx.onabort = () => reject(tx.error); });
    return result;
  } finally {
    db.close();
  }
}

/**
 * The notes on this device and whether their database is there, `{ present, notes }`, read without
 * creating it. Where the browser lists its databases, one it does not list is not there and nothing is
 * opened. That list does not wait behind the requests other tabs have made: as a deletion another tab had
 * held up ended, it left out the database that tab's open, queued behind the deletion, was making again
 * (Chrome, Firefox and WebKit). `inTurn` asks by opening instead, which waits its turn. A database without
 * the notes store holds no notes.
 */
async function read({ inTurn = false } = {}) {
  if (!inTurn && typeof indexedDB.databases === 'function') {
    const known = await indexedDB.databases().catch(() => null);
    if (known && !known.some((d) => d.name === DB_NAME)) return { present: false, notes: [] };
  }
  const db = await openExisting();
  if (!db) return { present: false, notes: [] };
  try {
    if (!db.objectStoreNames.contains(STORE)) return { present: false, notes: [] };
    return { present: true, notes: await request(db.transaction(STORE, 'readonly').objectStore(STORE).getAll()) };
  } finally {
    db.close();
  }
}

export const notes = {
  read,
  // Asking what is kept must not bring back an empty database after removeEverything().
  list: async (options) => (await read(options)).notes,
  async add(text) {
    const body = String(text).trim().slice(0, MAX_NOTE);
    if (!body) throw new Error('Write something first');
    const { notes: existing } = await read();
    if (existing.length >= MAX_NOTES) throw new Error(`The notebook keeps at most ${MAX_NOTES} notes`);
    const now = new Date().toISOString();
    return change(await openDb(), (s) => request(s.add({ text: body, created: now, online: navigator.onLine })));
  },
  /**
   * Delete the note the reader was shown, `{ id, created }`, and only that one. A database another tab removed
   * and made again numbers its notes from 1 again, so by then the same id may name another note, one that tab
   * has just saved: the note is deleted only if that id still holds the note saved at that time, read in the
   * same transaction. Answers `deleted`; `changed` when that id holds another note or none; `absent` when
   * there is no database, which is not created to delete from it.
   */
  async remove({ id, created }) {
    const db = await openExisting();
    if (!db) return 'absent';
    if (!db.objectStoreNames.contains(STORE)) { db.close(); return 'absent'; }
    return change(db, async (s) => {
      const stored = await request(s.get(id));
      if (stored?.created !== created) return 'changed';
      await request(s.delete(id));
      return 'deleted';
    });
  },
};

/** The registration for the notebook's own scope, if this browser has one. */
export async function registration(scope) {
  if (!('serviceWorker' in navigator)) return null;
  return (await navigator.serviceWorker.getRegistration(scope)) ?? null;
}

/**
 * What the page needs to render again: the page and the same-origin files it loaded. What its
 * scripts fetched is left out: a fetch() or XMLHttpRequest answer is data rather than the page, and
 * keeping it would hold a session check's answer, a name and an email, on the device; a beacon is a
 * report sent away. An image a script puts on the page is a file the page loaded like any other, a
 * signed-in reader's picture included, so `keep(url)` lets a page leave out what it must not hold.
 * The worker fetches each file again without the reader's cookies and refuses one its server marks
 * private or not to be stored (src/offline/sw.js), so such a picture is not kept either way.
 */
export function pageFiles(href, entries, keep = () => true) {
  const origin = new URL(href).origin;
  return [href.split('#')[0], ...entries
    .filter((e) => !['fetch', 'xmlhttprequest', 'beacon'].includes(e.initiatorType))
    .map((e) => e.name).filter((u) => new URL(u).origin === origin && keep(u))];
}

/**
 * Register the worker for `scope` and hand it what the page needs to render to keep (see pageFiles).
 * The answer says how many files are kept, how many could not be fetched and are not, and how many
 * were refused because their server marks them private or not to be stored.
 */
export async function install(scriptUrl, scope, { keep } = {}) {
  if (!('serviceWorker' in navigator)) throw new Error('This browser has no service workers');
  const reg = await navigator.serviceWorker.register(scriptUrl, { scope, updateViaCache: 'none' });
  const worker = reg.installing ?? reg.waiting ?? reg.active;
  // A worker that fails to install or activate becomes redundant: waiting for it to activate waited for ever.
  if (worker.state !== 'activated') {
    await new Promise((resolve, reject) => worker.addEventListener('statechange', () => {
      if (worker.state === 'activated') resolve();
      else if (worker.state === 'redundant') reject(new Error('The service worker did not install'));
    }));
  }
  const urls = pageFiles(location.href, performance.getEntriesByType('resource'), keep);
  const answer = await ask(reg.active, { type: 'keep', urls });
  return { registration: reg, ...answer };
}

/** Ask the active worker a question over a MessageChannel. */
export function ask(worker, message, timeout = 15000) {
  return new Promise((resolve, reject) => {
    if (!worker) return reject(new Error('No active service worker'));
    const channel = new MessageChannel();
    const timer = setTimeout(() => reject(new Error('The service worker did not answer')), timeout);
    channel.port1.onmessage = ({ data }) => { clearTimeout(timer); resolve(data); };
    worker.postMessage(message, [channel.port2]);
  });
}

/** Fetch the page again through the worker and report which source answered. */
export async function probe(url = location.href.split('#')[0]) {
  const t0 = performance.now();
  try {
    const response = await fetch(url, { cache: 'no-store' });
    return { source: response.headers.get('x-ph7x-source') ?? 'network, without the worker', status: response.status, ms: performance.now() - t0 };
  } catch (error) {
    return { source: 'none', status: 0, ms: performance.now() - t0, error: String(error?.message ?? error) };
  }
}

/**
 * What the notebook's cache holds, read without creating it: how many of the site's files, their size,
 * and whether one of them is `page`, the copy the page opens from offline. The worker's list of what it
 * keeps is not a file, and is on no origin of the site. With or without a worker, the page reads the
 * same cache: a tab stays controlled after removeEverything() until it is reloaded.
 */
export async function cached(page = location.href.split('#')[0]) {
  const none = { entries: 0, bytes: 0, page: false };
  if (!('caches' in self)) return none;
  // Every read names the cache, which never creates it: asking whether it is there and then opening it made
  // an empty one again when another tab removed it in between.
  const list = await caches.match(LIST, { cacheName: CACHE_NAME });
  if (!list) return none;
  let entries = 0, bytes = 0;
  for (const url of await list.json()) {
    if (new URL(url).origin !== location.origin) continue;
    const response = await caches.match(url, { cacheName: CACHE_NAME });
    if (!response) continue;
    entries++;
    bytes += (await response.blob()).size;
  }
  return { entries, bytes, page: Boolean(await caches.match(page, { cacheName: CACHE_NAME, ignoreSearch: true })) };
}

/**
 * Delete the caches an older version of the notebook made, for a page that has no registration left:
 * with one, activating its worker carries what such a cache may keep into this version's and deletes it,
 * and deleting it first would lose the reader's copy. Without one, nothing will carry it. A later
 * version's cache is not this page's to delete. Answers how many went.
 */
export async function forgetOldVersions() {
  if (!('caches' in self)) return 0;
  let deleted = 0;
  for (const name of await caches.keys()) {
    if (older(name) && (await caches.delete(name))) deleted++;
  }
  return deleted;
}

/** Resolve once `worker` has activated or given up, or after `ms`: a worker still installing or activating
 *  makes its cache when it activates, carrying an older version's files into it. */
function settledWorker(worker, ms) {
  if (!worker || worker.state === 'activated' || worker.state === 'redundant') return Promise.resolve();
  return new Promise((resolve) => {
    const timer = setTimeout(resolve, ms);
    worker.addEventListener('statechange', () => {
      if (worker.state === 'activated' || worker.state === 'redundant') { clearTimeout(timer); resolve(); }
    });
  });
}

/**
 * Unregister the worker, delete the notebook's cache, an older version's included, and delete the notes
 * database. `database` says what became of the database: `deleted`; `absent`, when this browser held
 * none, which a deletion answers as a success all the same; `waiting`, when the browser has not carried
 * the deletion out yet, because another tab of the site holds the database open, or asked for something
 * before this and has not had its answer, and it deletes the database once that tab lets go, so the next
 * open would wait behind the deletion and create it again; or `failed`. A deletion queued behind another
 * tab's gets no event at all until that one ends, so one that has no answer after `patience`
 * milliseconds is waiting too. `settled` resolves with the final answer, `waiting` excluded.
 * `databaseDeleted` is true when the database is gone, deleted or never there. One deletion is asked
 * for, and followed: a second one, sent to follow the first, waited behind an open another tab made in
 * between and deleted the note that tab had just saved.
 */
export async function removeEverything(scope, { patience = 1000 } = {}) {
  const reg = await registration(scope);
  const unregistered = reg ? await reg.unregister() : false;
  // A worker that had not activated yet goes on to activate, unregistered or not, and makes its cache then:
  // the caches are deleted once it has, or after five seconds.
  if (reg) await Promise.all([reg.installing, reg.waiting, reg.active].map((worker) => settledWorker(worker, 5000)));
  let cacheDeleted = false;
  if ('caches' in self) {
    for (const name of await caches.keys()) {
      if (name.startsWith(CACHE_PREFIX) && (await caches.delete(name))) cacheDeleted = true;
    }
  }
  let blocked;
  const waiting = new Promise((resolve) => { blocked = () => resolve('waiting'); });
  const settled = new Promise((resolve) => {
    let r;
    // A browser that refuses the deletion outright has the worker and the cache removed all the same.
    try { r = indexedDB.deleteDatabase(DB_NAME); } catch { return resolve('failed'); }
    const silent = setTimeout(() => blocked(), patience);
    // The version the database had before: 0 for one that did not exist.
    r.onsuccess = (e) => { clearTimeout(silent); resolve(e.oldVersion === 0 ? 'absent' : 'deleted'); };
    r.onerror = () => { clearTimeout(silent); resolve('failed'); };
    r.onblocked = () => blocked();
  });
  const database = await Promise.race([settled, waiting]);
  return { unregistered, cacheDeleted, database, databaseDeleted: database === 'deleted' || database === 'absent', settled };
}
