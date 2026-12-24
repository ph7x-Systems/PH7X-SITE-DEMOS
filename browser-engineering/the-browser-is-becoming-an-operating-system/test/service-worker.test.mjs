// The offline notebook's service worker, run in Node: the browser's cache, network and scope are
// replaced by plain objects that record what the worker asks of them.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const SOURCE = await readFile(new URL('../src/offline/sw.js', import.meta.url), 'utf8');
const ORIGIN = 'https://example.test';
const SCOPE = `${ORIGIN}/labs/offline-notebook/`;
const PAGE = SCOPE;
const CSS = `${ORIGIN}/assets/site.css?v=3`;
const SESSION = `${ORIGIN}/api/auth/session`;
const PICTURE = `${ORIGIN}/api/v1/me/picture`;
const LIST = 'https://ph7x.invalid/kept-urls';
const V1 = 'ph7x-offline-notebook-v1';
const V2 = 'ph7x-offline-notebook-v2';

/** What the site serves: a page and a stylesheet anyone may keep, a session check marked no-store and a
 *  signed-in reader's picture marked private, as ph7x.com marks them. */
const SITE = {
  [PAGE]: { body: '<!doctype html><title>Notebook</title>', headers: { 'cache-control': 'no-cache, must-revalidate' } },
  [CSS]: { body: 'body{}', headers: { 'cache-control': 'public, max-age=31536000, immutable' } },
  [SESSION]: { body: '{"signedIn":true,"name":"A Reader","email":"reader@example.test"}', headers: { 'cache-control': 'no-store' } },
  [PICTURE]: { body: 'PNG', headers: { 'cache-control': 'private, max-age=86400' } },
};

// What the worker answers is built in its own realm: compared as data.
const plain = (value) => JSON.parse(JSON.stringify(value));
const sorted = (values) => [...values].sort();

/** CacheStorage as the worker meets it: opening a name creates its cache, and a match given a cacheName
 *  never does. `made` records every cache that opening created, and `opens` counts every open. */
function cacheStorage() {
  const names = new Map();
  const made = [];
  let opens = 0;
  const keyOf = (r) => (typeof r === 'string' ? r : r.url).split('#')[0];
  const cache = (entries) => ({
    async put(r, response) {
      entries.set(keyOf(r), { status: response.status, headers: [...response.headers], body: await response.arrayBuffer() });
    },
    async match(r, { ignoreSearch = false } = {}) {
      const key = keyOf(r);
      const hit = entries.get(key)
        ?? (ignoreSearch ? [...entries].find(([u]) => u.split('?')[0] === key.split('?')[0])?.[1] : undefined);
      return hit && new Response(hit.body.slice(0), { status: hit.status, headers: hit.headers });
    },
    async keys() { return [...entries.keys()].map((url) => new Request(url)); },
    async delete(r) { return entries.delete(keyOf(r)); },
  });
  return {
    names,
    made,
    get opens() { return opens; },
    urls: (name) => sorted(names.get(name)?.keys() ?? []),
    async open(name) {
      opens++;
      if (!names.has(name)) { made.push(name); names.set(name, new Map()); }
      return cache(names.get(name));
    },
    async has(name) { return names.has(name); },
    async delete(name) { return names.delete(name); },
    async keys() { return [...names.keys()]; },
    async match(r, { cacheName, ignoreSearch } = {}) {
      if (cacheName) return names.has(cacheName) ? cache(names.get(cacheName)).match(r, { ignoreSearch }) : undefined;
      for (const entries of names.values()) {
        const hit = await cache(entries).match(r, { ignoreSearch });
        if (hit) return hit;
      }
      return undefined;
    },
  };
}

/** The worker, loaded as a browser loads it, with the site's files on a network that can be cut. Its wait for
 *  the older worker's last answer, longer than the 4 s it gives the network, is not waited out: it runs at
 *  once, or, given `later`, when the test runs what it holds. */
function worker({ caches = cacheStorage(), site = SITE, later = null } = {}) {
  const listeners = {};
  const network = { offline: false, down: new Set(), requests: [] };
  const self = {
    location: new URL(`${SCOPE}sw.js`),
    registration: { scope: SCOPE },
    clients: { claim: async () => {} },
    skipWaiting() {},
    addEventListener(type, fn) { (listeners[type] ??= []).push(fn); },
  };
  async function fetch(input, init = {}) {
    const url = (typeof input === 'string' ? input : input.url).split('#')[0];
    network.requests.push({ url, credentials: init.credentials ?? input.credentials ?? 'same-origin', cache: init.cache });
    if (network.offline || network.down.has(url)) throw new TypeError('Failed to fetch');
    const file = site[url];
    return file ? new Response(file.body, { status: 200, headers: file.headers }) : new Response('Not found', { status: 404 });
  }
  const timer = (fn, ms) => (ms > 4000 ? (later ? later.push(fn) : setTimeout(fn, 0)) : setTimeout(fn, ms));
  vm.runInContext(SOURCE, vm.createContext({ self, caches, fetch, Response, Request, Headers, URL, AbortController, setTimeout: timer, clearTimeout }));
  async function dispatch(type, init) {
    const waits = [];
    let responded;
    const event = { ...init, waitUntil: (p) => waits.push(p), respondWith: (p) => { responded = p; } };
    for (const listener of listeners[type] ?? []) listener(event);
    await Promise.all(waits);
    // Wrapped, so that an async function returning it does not settle it first.
    return { responded };
  }
  return {
    caches,
    network,
    activate: () => dispatch('activate', {}),
    async ask(data) {
      let reply;
      await dispatch('message', { data, ports: [{ postMessage: (m) => { reply = m; } }] });
      return plain(reply);
    },
    /** A request from a page the worker controls: undefined when the worker does not answer it. */
    async get(url, { destination = 'document', method = 'GET' } = {}) {
      const { responded } = await dispatch('fetch', { request: { url, method, destination, credentials: 'include' } });
      return responded?.catch((error) => ({ error }));
    },
  };
}

async function listOf(caches, name) {
  return sorted(await (await caches.match(LIST, { cacheName: name })).json());
}

test('what the page names is kept, fetched without the reader\'s cookies, and never a file its server marks no-store or private', async () => {
  const sw = worker();
  await sw.activate();
  assert.deepEqual(await sw.ask({ type: 'keep', urls: [`${PAGE}#notes`, CSS, SESSION, PICTURE] }), { kept: 2, failed: 0, refused: 2 });
  assert.deepEqual(sw.caches.urls(V2), sorted([PAGE, CSS, LIST]));
  assert.deepEqual(await listOf(sw.caches, V2), sorted([PAGE, CSS]));
  assert.equal(sw.network.requests.length, 4);
  assert.ok(sw.network.requests.every((r) => r.credentials === 'omit' && r.cache === 'no-store'));
});

test('answering a request never writes the cache, so a cache the page removed is not made again', async () => {
  const sw = worker();
  await sw.activate();
  await sw.ask({ type: 'keep', urls: [PAGE, CSS] });
  await sw.caches.delete(V2); // what removeEverything() does from the page, while the worker still answers for it
  const made = sw.caches.made.length;
  for (const offline of [false, true]) {
    sw.network.offline = offline;
    await sw.get(PAGE);
    await sw.get(CSS, { destination: 'style' });
    await sw.get(PICTURE, { destination: 'image' });
    assert.deepEqual(await sw.ask({ type: 'stats' }), { cache: V2, entries: 0, bytes: 0 });
  }
  assert.equal(await sw.caches.has(V2), false);
  assert.equal(sw.caches.made.length, made);
});

test('counting what is kept opens no cache, so a page removing it meanwhile does not see it made again', async () => {
  const sw = worker();
  await sw.activate();
  await sw.ask({ type: 'keep', urls: [PAGE, CSS] });
  const opens = sw.caches.opens;
  assert.deepEqual(await sw.ask({ type: 'stats' }), { cache: V2, entries: 2, bytes: SITE[PAGE].body.length + SITE[CSS].body.length });
  assert.equal(sw.caches.opens, opens);
});

test('offline, the worker answers from what it kept and says where each answer came from', async () => {
  const sw = worker();
  await sw.activate();
  await sw.ask({ type: 'keep', urls: [PAGE, CSS] });
  assert.equal((await sw.get(PAGE)).headers.get('x-ph7x-source'), 'network');
  sw.network.offline = true;
  const page = await sw.get(PAGE);
  assert.deepEqual([page.status, page.headers.get('x-ph7x-source')], [200, 'cache']);
  // A later version of a kept file, another `?v=`, is answered with the one kept.
  const css = await sw.get(`${ORIGIN}/assets/site.css?v=4`, { destination: 'style' });
  assert.deepEqual([css.status, css.headers.get('x-ph7x-source'), await css.text()], [200, 'cache', 'body{}']);
  const missing = await sw.get(`${SCOPE}elsewhere/`);
  assert.deepEqual([missing.status, missing.headers.get('x-ph7x-source')], [503, 'none']);
});

test('requests the worker does not own pass it by untouched', async () => {
  const sw = worker();
  await sw.activate();
  await sw.ask({ type: 'keep', urls: [PAGE, CSS] });
  assert.equal(await sw.get(PAGE, { method: 'POST' }), undefined);
  assert.equal(await sw.get('https://cdn.example.net/tag.js', { destination: 'script' }), undefined);
  // A script's own fetch() outside the scope, the session check among them, has no destination.
  assert.equal(await sw.get(SESSION, { destination: '' }), undefined);
  // A file outside the scope that was not kept goes to the network as it is, and is not kept.
  const picture = await sw.get(PICTURE, { destination: 'image' });
  assert.deepEqual([picture.status, picture.headers.get('x-ph7x-source')], [200, null]);
  assert.deepEqual(sw.caches.urls(V2), sorted([PAGE, CSS, LIST]));
});

test('a second keep replaces the first, and a file that cannot be fetched again keeps its earlier copy', async () => {
  const OLD = `${ORIGIN}/_astro/lab.1a2b.js`;
  const NEW = `${ORIGIN}/_astro/lab.3c4d.js`;
  const sw = worker({ site: { ...SITE, [OLD]: { body: 'old()' }, [NEW]: { body: 'next()' } } });
  await sw.activate();
  assert.deepEqual(await sw.ask({ type: 'keep', urls: [PAGE, CSS, OLD] }), { kept: 3, failed: 0, refused: 0 });
  sw.network.down.add(CSS);
  assert.deepEqual(await sw.ask({ type: 'keep', urls: [PAGE, CSS, NEW] }), { kept: 3, failed: 0, refused: 0 });
  assert.deepEqual(sw.caches.urls(V2), sorted([PAGE, CSS, NEW, LIST]));
  assert.deepEqual(await listOf(sw.caches, V2), sorted([PAGE, CSS, NEW]));
});

test('a keep that kept nothing leaves no cache behind', async () => {
  const sw = worker();
  await sw.activate();
  sw.network.offline = true;
  assert.deepEqual(await sw.ask({ type: 'keep', urls: [PAGE, CSS] }), { kept: 0, failed: 2, refused: 0 });
  assert.equal(await sw.caches.has(V2), false);
});

// The first version's cache as it was left on a signed-in reader's device: the page and its stylesheet,
// and the session check's answer and the picture that version kept as well.
async function firstVersion(caches, urls = [PAGE, CSS, SESSION, PICTURE]) {
  const old = await caches.open(V1);
  for (const url of urls) await old.put(url, new Response(SITE[url].body, { headers: SITE[url].headers }));
  await old.put(LIST, new Response(JSON.stringify(urls), { headers: { 'content-type': 'application/json' } }));
}

test('activating carries an older version\'s files into this one, without what this one never keeps, and touches no other cache', async () => {
  const caches = cacheStorage();
  await firstVersion(caches);
  await (await caches.open('another-feature')).put(`${ORIGIN}/data.json`, new Response('{}'));
  const sw = worker({ caches });
  await sw.activate();
  assert.deepEqual(sorted(caches.names.keys()), sorted(['another-feature', V2]));
  assert.deepEqual(caches.urls(V2), sorted([PAGE, CSS, LIST]));
  assert.deepEqual(await listOf(caches, V2), sorted([PAGE, CSS]));
  assert.deepEqual(caches.urls('another-feature'), [`${ORIGIN}/data.json`]);
  sw.network.offline = true;
  assert.equal((await sw.get(PAGE)).headers.get('x-ph7x-source'), 'cache');
});

test('an older version that kept nothing this one may keep is deleted, and no cache is made for it', async () => {
  const caches = cacheStorage();
  await firstVersion(caches, [SESSION, PICTURE]);
  const sw = worker({ caches });
  await sw.activate();
  assert.deepEqual([...caches.names.keys()], []);
});

test('what this version already kept stays as it is, and an older version is only deleted', async () => {
  const caches = cacheStorage();
  const v2 = await caches.open(V2);
  await v2.put(PAGE, new Response(SITE[PAGE].body, { headers: SITE[PAGE].headers }));
  await v2.put(LIST, new Response(JSON.stringify([PAGE])));
  await firstVersion(caches);
  const sw = worker({ caches });
  await sw.activate();
  assert.deepEqual([...caches.names.keys()], [V2]);
  assert.deepEqual(caches.urls(V2), sorted([PAGE, LIST]));
});

test('an older version\'s cache its worker writes again after this one took over is deleted by the next request, and no other cache', async () => {
  const caches = cacheStorage();
  await firstVersion(caches);
  await (await caches.open('another-feature')).put(`${ORIGIN}/data.json`, new Response('{}'));
  const sw = worker({ caches });
  await sw.activate();
  // The older worker finishes answering the picture after the activation, and writes it where it always did.
  await (await caches.open(V1)).put(PICTURE, new Response(SITE[PICTURE].body, { headers: SITE[PICTURE].headers }));
  // A script's own request, which the worker does not answer, is enough to delete it.
  assert.equal(await sw.get(SESSION, { destination: '' }), undefined);
  assert.deepEqual(sorted(caches.names.keys()), sorted(['another-feature', V2]));
  assert.deepEqual(caches.urls(V2), sorted([PAGE, CSS, LIST]));
  assert.deepEqual(caches.urls('another-feature'), [`${ORIGIN}/data.json`]);
});

test('an older version\'s cache written after the last request this worker answered is deleted once the older worker has given up on all of them', async () => {
  const caches = cacheStorage();
  await firstVersion(caches);
  await (await caches.open('another-feature')).put(`${ORIGIN}/data.json`, new Response('{}'));
  const later = [];
  const sw = worker({ caches, later });
  await sw.activate();
  // The first request after the takeover is answered before the older worker writes the picture again, and no
  // request follows it.
  const answered = sw.get(PAGE);
  await new Promise((resolve) => setTimeout(resolve, 10));
  await (await caches.open(V1)).put(PICTURE, new Response(SITE[PICTURE].body, { headers: SITE[PICTURE].headers }));
  assert.equal(later.length, 1);
  later.shift()();
  await answered;
  assert.deepEqual(sorted(caches.names.keys()), sorted(['another-feature', V2]));
  assert.deepEqual(caches.urls(V2), sorted([PAGE, CSS, LIST]));
  // That request alone waits: the next one does not.
  await sw.get(CSS, { destination: 'style' });
  assert.equal(later.length, 0);
});

test('a later version\'s cache is not this worker\'s to carry or delete', async () => {
  const caches = cacheStorage();
  const V3 = 'ph7x-offline-notebook-v3';
  await (await caches.open(V3)).put(PAGE, new Response('next'));
  await firstVersion(caches);
  const sw = worker({ caches });
  await sw.activate();
  await sw.get(PAGE);
  assert.deepEqual(sorted(caches.names.keys()), sorted([V2, V3]));
  assert.deepEqual(caches.urls(V3), [PAGE]);
});
