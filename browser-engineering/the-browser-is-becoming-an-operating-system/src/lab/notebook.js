/**
 * The offline notebook's storage and its service worker, without any UI.
 *
 * Notes live in IndexedDB on this device. The service worker keeps a copy of
 * the notebook page and the files it loaded, so the page opens with no
 * network. `removeEverything()` undoes all of it: the registration, the cache
 * and the database.
 */
const DB_NAME = 'ph7x-offline-notebook';
const STORE = 'notes';
export const CACHE_NAME = 'ph7x-offline-notebook-v1';
export const MAX_NOTE = 2000;
export const MAX_NOTES = 200;

function request(r) {
  return new Promise((resolve, reject) => { r.onsuccess = () => resolve(r.result); r.onerror = () => reject(r.error); });
}

function openDb() {
  const r = indexedDB.open(DB_NAME, 1);
  r.onupgradeneeded = () => r.result.createObjectStore(STORE, { keyPath: 'id', autoIncrement: true });
  // A deletion another tab of the site asks for waits for every open connection: this one lets go.
  return request(r).then((db) => { db.onversionchange = () => db.close(); return db; });
}

/**
 * Whether this browser holds the notes, asked without creating their database, because opening one
 * creates it. Where the browser lists its databases, the list answers. Elsewhere the database is
 * opened with no version: one that exists opens as it is, and one that does not is created at its
 * first version, so that creation is aborted, and an aborted first version leaves no database
 * (observed in Chrome, Firefox and WebKit). The error the abort raises is the answer no; any other is
 * the browser refusing, which is reported rather than read as an empty notebook. A database without
 * the notes store holds no notes.
 */
async function held() {
  if (typeof indexedDB.databases === 'function') {
    const known = await indexedDB.databases().catch(() => null);
    if (known) return known.some((d) => d.name === DB_NAME);
  }
  return new Promise((resolve, reject) => {
    const r = indexedDB.open(DB_NAME);
    r.onupgradeneeded = () => r.transaction?.abort();
    r.onsuccess = () => { const db = r.result, has = db.objectStoreNames.contains(STORE); db.close(); resolve(has); };
    r.onerror = (e) => {
      if (r.error?.name !== 'AbortError') return reject(r.error);
      e.preventDefault?.();
      resolve(false);
    };
  });
}

async function store(mode, fn) {
  const db = await openDb();
  try {
    const tx = db.transaction(STORE, mode);
    const result = await fn(tx.objectStore(STORE));
    await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onerror = () => reject(tx.error); tx.onabort = () => reject(tx.error); });
    return result;
  } finally {
    db.close();
  }
}

export const notes = {
  // Asking what is kept must not bring back an empty database after removeEverything().
  list: async () => ((await held()) ? store('readonly', (s) => request(s.getAll())) : []),
  async add(text) {
    const body = String(text).trim().slice(0, MAX_NOTE);
    if (!body) throw new Error('Write something first');
    const existing = await notes.list();
    if (existing.length >= MAX_NOTES) throw new Error(`The notebook keeps at most ${MAX_NOTES} notes`);
    const now = new Date().toISOString();
    return store('readwrite', (s) => request(s.add({ text: body, created: now, online: navigator.onLine })));
  },
  remove: (id) => store('readwrite', (s) => request(s.delete(id))),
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
 */
export function pageFiles(href, entries, keep = () => true) {
  const origin = new URL(href).origin;
  return [href.split('#')[0], ...entries
    .filter((e) => !['fetch', 'xmlhttprequest', 'beacon'].includes(e.initiatorType))
    .map((e) => e.name).filter((u) => new URL(u).origin === origin && keep(u))];
}

/** Register the worker for `scope` and hand it what the page needs to render to keep (see pageFiles). */
export async function install(scriptUrl, scope, { keep } = {}) {
  if (!('serviceWorker' in navigator)) throw new Error('This browser has no service workers');
  const reg = await navigator.serviceWorker.register(scriptUrl, { scope, updateViaCache: 'none' });
  const worker = reg.installing ?? reg.waiting ?? reg.active;
  if (worker.state !== 'activated') {
    await new Promise((resolve) => worker.addEventListener('statechange', () => worker.state === 'activated' && resolve()));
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
 * Unregister the worker, delete its cache and delete the notes database. `database` says what became
 * of the database: `deleted`; `absent`, when this browser held none, which a deletion answers as a
 * success all the same; `waiting`, when another tab of the site holds it open, and the browser deletes
 * it once that tab lets go, so the next open would wait behind the deletion and create it again; or
 * `failed`. `settled` resolves with the final answer, `waiting` excluded. `databaseDeleted` is true
 * when the database is gone, deleted or never there.
 */
export async function removeEverything(scope) {
  const reg = await registration(scope);
  const unregistered = reg ? await reg.unregister() : false;
  const cacheDeleted = 'caches' in self ? await caches.delete(CACHE_NAME) : false;
  let blocked;
  const waiting = new Promise((resolve) => { blocked = () => resolve('waiting'); });
  const settled = new Promise((resolve) => {
    const r = indexedDB.deleteDatabase(DB_NAME);
    // The version the database had before: 0 for one that did not exist.
    r.onsuccess = (e) => resolve(e.oldVersion === 0 ? 'absent' : 'deleted');
    r.onerror = () => resolve('failed');
    r.onblocked = () => blocked();
  });
  const database = await Promise.race([settled, waiting]);
  return { unregistered, cacheDeleted, database, databaseDeleted: database === 'deleted' || database === 'absent', settled };
}
