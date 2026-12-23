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
  return request(r);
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
  list: () => store('readonly', (s) => request(s.getAll())),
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

/** Register the worker for `scope` and hand it the page's own same-origin files to keep. */
export async function install(scriptUrl, scope) {
  if (!('serviceWorker' in navigator)) throw new Error('This browser has no service workers');
  const reg = await navigator.serviceWorker.register(scriptUrl, { scope, updateViaCache: 'none' });
  const worker = reg.installing ?? reg.waiting ?? reg.active;
  if (worker.state !== 'activated') {
    await new Promise((resolve) => worker.addEventListener('statechange', () => worker.state === 'activated' && resolve()));
  }
  const urls = [location.href.split('#')[0],
    ...performance.getEntriesByType('resource').map((e) => e.name).filter((u) => new URL(u).origin === location.origin)];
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

/** Unregister the worker, delete its cache and delete the notes database. */
export async function removeEverything(scope) {
  const reg = await registration(scope);
  const unregistered = reg ? await reg.unregister() : false;
  const cacheDeleted = 'caches' in self ? await caches.delete(CACHE_NAME) : false;
  const databaseDeleted = await new Promise((resolve) => {
    const r = indexedDB.deleteDatabase(DB_NAME);
    r.onsuccess = () => resolve(true);
    r.onerror = () => resolve(false);
    r.onblocked = () => resolve(false);
  });
  return { unregistered, cacheDeleted, databaseDeleted };
}
