/*
 * The offline notebook's service worker.
 *
 * Registered with the notebook's own directory as its scope, so it controls
 * that page and no other: the rest of the site is never intercepted, cached or
 * changed by it. It answers only for the URLs the notebook asked it to keep
 * (the page and the files the page itself rendered). A script's own request
 * outside the scope, such as an API call, is not intercepted at all; any other
 * file it was not asked to keep is fetched from the network unchanged.
 *
 * Strategy: network first, cache second. Online, the reader always gets the
 * current page; offline, the copy kept here. Each response it answers carries
 * `x-ph7x-source: network` or `cache` so the page can say which one it got.
 *
 * The copy changes only when the page asks the worker to keep it: answering a
 * request never writes it, so once the page removes the cache, a worker still
 * answering for a tab cannot bring it back. What it keeps is fetched without
 * the reader's cookies, as any visitor would be served it, and a response its
 * server marks `no-store` or `private` is never kept: a session check's answer
 * and a signed-in reader's picture are both marked so.
 */
const CACHE = 'ph7x-offline-notebook-v2';
const PREFIX = 'ph7x-offline-notebook-';
const LIST = 'https://ph7x.invalid/kept-urls';
const TIMEOUT_MS = 4000;
/** A cache an older version of the notebook made: never this version's, and never a later one's, beside
 *  which this worker may still be answering a request when that one takes over. */
const older = (name) => {
  const version = /^ph7x-offline-notebook-v(\d+)$/.exec(name);
  return Boolean(version) && Number(version[1]) < Number(CACHE.slice(PREFIX.length + 1));
};

/** A response the notebook may keep: one its server marks `no-store` is not to be stored, and one marked `private` is one reader's. */
function storable(response) {
  const control = (response.headers.get('cache-control') ?? '').toLowerCase();
  return response.ok && !/(?:^|[\s,])(?:no-store|private)(?:[\s,=]|$)/.test(control);
}

async function listed(cache) {
  const list = await cache.match(LIST);
  return list ? list.json() : [];
}

const listing = (urls) => new Response(JSON.stringify(urls), { headers: { 'content-type': 'application/json' } });

self.addEventListener('install', () => self.skipWaiting());

/**
 * An older version's cache, carried into this one without what this version never keeps, then deleted.
 * The first version kept what the page's scripts fetched too: a session check's answer, a name and an
 * email, and a signed-in reader's picture. Its files are carried only into a version that has kept
 * nothing yet, and only those their server lets anyone keep, so a cache is made here only to hold some.
 */
async function carry(name) {
  const old = await caches.open(name);
  if (!(await caches.has(CACHE))) {
    const files = [];
    for (const url of await listed(old)) {
      const response = await old.match(url);
      if (response && storable(response)) files.push([url, response]);
    }
    if (files.length) {
      const cache = await caches.open(CACHE);
      for (const [url, response] of files) await cache.put(url, response);
      await cache.put(LIST, listing(files.map(([url]) => url)));
    }
  }
  await caches.delete(name);
}

/** When this worker took over from an older one, if it has in this run. */
let tookOver = 0;

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    for (const name of await caches.keys()) {
      if (older(name)) await carry(name);
    }
    tookOver = Date.now();
    await self.clients.claim();
  })());
});

/**
 * An older version's cache written again after this version took over: a request the older worker was
 * still answering then finishes afterwards, and the first version wrote what it answered, a signed-in
 * reader's picture among it. Each request that reaches this worker deletes such a cache. The older worker
 * gives up on the network after TIMEOUT_MS, so its last answer is written by SETTLED_MS after the
 * takeover; the first request after the takeover also looks again then, for an answer written after the
 * last request this worker saw.
 */
const SETTLED_MS = TIMEOUT_MS + 2000;
let lookedAgain = false;

async function forgetOlder() {
  for (const name of await caches.keys()) {
    if (older(name)) await caches.delete(name);
  }
}

self.addEventListener('fetch', (event) => {
  event.waitUntil(forgetOlder());
  if (!tookOver || lookedAgain) return;
  lookedAgain = true;
  const left = tookOver + SETTLED_MS - Date.now();
  if (left > 0) event.waitUntil(new Promise((resolve) => setTimeout(resolve, left)).then(forgetOlder));
});

/** The kept files by path: a later version of the same file (another `?v=`) is still one the notebook keeps.
 *  Read without opening the cache, because opening one that is not there creates it. */
async function keptPaths() {
  const list = await caches.match(LIST, { cacheName: CACHE });
  return new Set((list ? await list.json() : []).map((href) => { const u = new URL(href); return u.origin + u.pathname; }));
}

function labelled(response, source) {
  const headers = new Headers(response.headers);
  headers.set('x-ph7x-source', source);
  return new Response(response.body, { status: response.status, statusText: response.statusText, headers });
}

async function networkFirst(request) {
  const key = request.url.split('#')[0];
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), TIMEOUT_MS);
  try {
    // The answer goes to the page and nowhere else: the copy is written only when the page asks to keep it.
    return labelled(await fetch(request, { signal: controller.signal, cache: 'no-store' }), 'network');
  } catch {
    // The exact address first, then the same path with any query: the site versions its files as `?v=`.
    const kept = (await caches.match(key, { cacheName: CACHE })) ?? (await caches.match(key, { cacheName: CACHE, ignoreSearch: true }));
    if (kept) return labelled(kept, 'cache');
    return new Response('Offline, and this address was not kept by the notebook.', {
      status: 503, headers: { 'content-type': 'text/plain; charset=utf-8', 'x-ph7x-source': 'none' },
    });
  } finally {
    clearTimeout(timer);
  }
}

// #region service-worker-scope
self.addEventListener('fetch', (event) => {
  const { request } = event;
  if (request.method !== 'GET') return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  const inScope = url.href.startsWith(self.registration.scope);
  // A script's own fetch() outside the scope (an API call, a session check)
  // has no destination: it is never intercepted, so the browser handles it
  // exactly as it would without this worker.
  if (!inScope && request.destination === '') return;
  event.respondWith((async () => {
    if (inScope || (await keptPaths()).has(url.origin + url.pathname)) return networkFirst(request);
    return fetch(request);
  })());
});
// #endregion

/**
 * Keep the files the page names, in place of what an earlier keep kept: a file the page no longer loads
 * does not stay, and one that cannot be fetched now keeps its earlier copy. Each is fetched without the
 * reader's cookies, so the copy is what any visitor would be served and never one reader's.
 */
async function keep(urls) {
  const wanted = [...new Set(urls.map((u) => new URL(u, self.location.href))
    .filter((u) => u.origin === self.location.origin && (u.protocol === 'https:' || u.protocol === 'http:'))
    .map((u) => { u.hash = ''; return u.href; }))];
  const cache = await caches.open(CACHE);
  const before = new Set(await listed(cache));
  const kept = [], failed = [];
  let refused = 0;
  await Promise.all(wanted.map(async (url) => {
    try {
      const response = await fetch(url, { cache: 'no-store', credentials: 'omit' });
      if (!response.ok) throw new Error(`${response.status} ${url}`);
      if (!storable(response)) { refused++; return; }
      await cache.put(url, response);
      kept.push(url);
    } catch {
      failed.push(url);
    }
  }));
  let lost = 0;
  for (const url of failed) {
    const earlier = before.has(url) ? await cache.match(url) : null;
    if (earlier && storable(earlier)) kept.push(url);
    else lost++;
  }
  const now = new Set(kept);
  if (!now.size) {
    // Nothing to open the page from: no empty cache is left behind to be counted or removed.
    await caches.delete(CACHE);
    return { kept: 0, failed: lost, refused };
  }
  for (const request of await cache.keys()) {
    if (request.url !== LIST && !now.has(request.url)) await cache.delete(request);
  }
  await cache.put(LIST, listing([...now]));
  return { kept: now.size, failed: lost, refused };
}

/** How many files the cache holds and their size. Every read names the cache, which never creates it: asking
 *  whether it is there and then opening it made an empty one again when a page removed it in between. */
async function stats() {
  const list = await caches.match(LIST, { cacheName: CACHE });
  let entries = 0, bytes = 0;
  for (const url of list ? await list.json() : []) {
    const response = await caches.match(url, { cacheName: CACHE });
    if (!response) continue;
    entries++;
    bytes += (await response.blob()).size;
  }
  return { cache: CACHE, entries, bytes };
}

self.addEventListener('message', (event) => {
  const { type, urls } = event.data ?? {};
  const reply = (message) => event.ports[0]?.postMessage(message);
  if (type === 'keep') event.waitUntil(keep(Array.isArray(urls) ? urls : []).then(reply));
  else if (type === 'stats') event.waitUntil(stats().then(reply));
});
