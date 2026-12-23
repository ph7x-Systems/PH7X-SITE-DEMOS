/**
 * A static server for the laboratories and the bench, with no dependency.
 *
 *   node bench/serve.mjs [--port 8787] [--host 127.0.0.1]
 *
 * Two views of the same files:
 *   /...            ordinary responses, as most of the web serves them
 *   /isolated/...   the same files with Cross-Origin-Opener-Policy: same-origin
 *                   and Cross-Origin-Embedder-Policy: require-corp, which make
 *                   the page cross-origin isolated (SharedArrayBuffer, shared
 *                   WebAssembly memory)
 *
 * 127.0.0.1 is a secure context, so WebGPU, OPFS and service workers are
 * available without a certificate.
 *
 * The one bare import in the source, '@sqlite.org/sqlite-wasm', is rewritten
 * to the package's browser entry in node_modules, so no bundler is needed.
 * POST /results accepts a report from the bench page; see bench/run.mjs.
 */
import { createServer } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = fileURLToPath(new URL('..', import.meta.url));
const SQLITE = '/node_modules/@sqlite.org/sqlite-wasm/dist/index.mjs';
const MAX_REPORT = 8 * 1024 * 1024;

const TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.txt': 'text/plain; charset=utf-8',
};

const ISOLATION = {
  'Cross-Origin-Opener-Policy': 'same-origin',
  'Cross-Origin-Embedder-Policy': 'require-corp',
  'Cross-Origin-Resource-Policy': 'same-origin',
};

/** Resolve a URL path inside ROOT, refusing anything that climbs out of it. */
function resolvePath(pathname) {
  const decoded = decodeURIComponent(pathname);
  const file = normalize(join(ROOT, decoded));
  if (!file.startsWith(ROOT.endsWith(sep) ? ROOT : ROOT + sep)) return null;
  return file;
}

export function startServer({ port = 8787, host = '127.0.0.1', onReport = null } = {}) {
  const server = createServer(async (request, response) => {
    const url = new URL(request.url, `http://${request.headers.host}`);
    const isolated = url.pathname === '/isolated' || url.pathname.startsWith('/isolated/');
    const prefix = isolated ? '/isolated' : '';
    const path = isolated ? url.pathname.slice('/isolated'.length) || '/' : url.pathname;
    const headers = { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff', ...(isolated ? ISOLATION : {}) };

    if (request.method === 'POST' && path === '/results') {
      let size = 0;
      const parts = [];
      for await (const part of request) {
        size += part.length;
        if (size > MAX_REPORT) { response.writeHead(413, headers).end(); return; }
        parts.push(part);
      }
      try {
        const report = JSON.parse(Buffer.concat(parts).toString('utf8'));
        await onReport?.(report);
        response.writeHead(204, headers).end();
      } catch (error) {
        response.writeHead(400, { ...headers, 'Content-Type': 'text/plain' }).end(String(error.message));
      }
      return;
    }
    if (request.method !== 'GET' && request.method !== 'HEAD') {
      response.writeHead(405, headers).end();
      return;
    }

    let file = resolvePath(path.endsWith('/') ? path + 'index.html' : path);
    try {
      if (!file) throw Object.assign(new Error('outside'), { code: 'ENOENT' });
      if ((await stat(file)).isDirectory()) {
        response.writeHead(301, { ...headers, Location: `${prefix}${path}/` }).end();
        return;
      }
      let body = await readFile(file);
      const type = TYPES[extname(file)] ?? 'application/octet-stream';
      if (type.startsWith('text/javascript')) {
        body = body.toString('utf8').replaceAll("from '@sqlite.org/sqlite-wasm'", `from '${prefix}${SQLITE}'`);
      }
      response.writeHead(200, { ...headers, 'Content-Type': type });
      response.end(request.method === 'HEAD' ? undefined : body);
    } catch (error) {
      response.writeHead(error.code === 'ENOENT' ? 404 : 500, { ...headers, 'Content-Type': 'text/plain' })
        .end(error.code === 'ENOENT' ? 'Not found' : 'Server error');
    }
  });
  return new Promise((resolve) => server.listen(port, host, () => resolve(server)));
}

if (process.argv[1] && fileURLToPath(import.meta.url) === normalize(process.argv[1])) {
  const arg = (name, fallback) => {
    const i = process.argv.indexOf(`--${name}`);
    return i > 0 ? process.argv[i + 1] : fallback;
  };
  const port = Number(arg('port', 8787));
  const host = arg('host', '127.0.0.1');
  await startServer({ port, host, onReport: (r) => console.log(`report from ${r.browser?.userAgent ?? 'a browser'}`) });
  console.log(`Bench:            http://${host}:${port}/bench/`);
  console.log(`Bench, isolated:  http://${host}:${port}/isolated/bench/`);
}
