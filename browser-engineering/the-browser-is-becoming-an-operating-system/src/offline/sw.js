/*
 * The offline notebook's service worker.
 *
 * Registered with the notebook's own directory as its scope, so it controls
 * that page and no other: the rest of the site is never intercepted, cached or
 * changed by it. It answers only for the URLs the notebook asked it to keep
 * (the page and the files the page itself loaded). A script's own request
 * outside the scope, such as an API call, is not intercepted at all; any other
 * file it was not asked to keep is fetched from the network unchanged.
 *
 * Strategy: network first, cache second. Online, the reader always gets the
 * current page; offline, the copy kept here. Each response it answers carries
 * `x-ph7x-source: network` or `cache` so the page can say which one it got.
 */
const CACHE = 'ph7x-offline-notebook-v1';
const LIST = 'https://ph7x.invalid/kept-urls';
const TIMEOUT_MS = 4000;

self.addEventListener('install', () => self.skipWaiting());

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    for (const name of await caches.keys()) {
      if (name.startsWith('ph7x-offline-notebook-') && name !== CACHE) await caches.delete(name);
    }
    await self.clients.claim();
  })());
});

/** The kept files by path: a later version of the same file (another `?v=`) is still one the notebook keeps. */
async function keptPaths() {
  const cache = await caches.open(CACHE);
  const list = await cache.match(LIST);
  return new Set((list ? await list.json() : []).map((href) => { const u = new URL(href); return u.origin + u.pathname; }));
}

function labelled(response, source) {
  const headers = new Headers(response.headers);
  headers.set('x-ph7x-source', source);
  return new Response(response.body, { status: response.status, statusText: response.statusText, headers });
}

async function networkFirst(request) {
  const key = request.url.split('#')[0];
  const cache = await caches.open(CACHE);
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), TIMEOUT_MS);
  try {
    const response = await fetch(request, { signal: controller.signal, cache: 'no-store' });
    if (response.ok) await cache.put(key, response.clone());
    return labelled(response, 'network');
  } catch {
    // The exact address first, then the same path with any query: the site versions its files as `?v=`.
    const kept = (await cache.match(key)) ?? (await cache.match(key, { ignoreSearch: true }));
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

self.addEventListener('message', (event) => {
  const { type, urls } = event.data ?? {};
  const reply = (message) => event.ports[0]?.postMessage(message);
  if (type === 'keep') {
    event.waitUntil((async () => {
      const cache = await caches.open(CACHE);
      const wanted = [...new Set(urls)].map((u) => new URL(u, self.location.href))
        .filter((u) => u.origin === self.location.origin && (u.protocol === 'https:' || u.protocol === 'http:'))
        .map((u) => { u.hash = ''; return u.href; });
      const results = await Promise.allSettled(wanted.map(async (u) => {
        const response = await fetch(u, { cache: 'no-store' });
        if (!response.ok) throw new Error(`${response.status} ${u}`);
        await cache.put(u, response);
        return u;
      }));
      const kept = results.filter((r) => r.status === 'fulfilled').map((r) => r.value);
      await cache.put(LIST, new Response(JSON.stringify(kept), { headers: { 'content-type': 'application/json' } }));
      reply({ kept: kept.length, failed: results.length - kept.length });
    })());
  } else if (type === 'stats') {
    event.waitUntil((async () => {
      const cache = await caches.open(CACHE);
      let bytes = 0;
      const requests = (await cache.keys()).filter((r) => r.url !== LIST);
      for (const r of requests) bytes += (await (await cache.match(r)).blob()).size;
      reply({ cache: CACHE, entries: requests.length, bytes });
    })());
  }
});
