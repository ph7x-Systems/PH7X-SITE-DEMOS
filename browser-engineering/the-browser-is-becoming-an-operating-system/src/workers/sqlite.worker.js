/**
 * SQLite, compiled to WebAssembly by the SQLite project, in a dedicated worker.
 *
 * Persistence uses the "opfs-sahpool" VFS: a pool of files in the origin
 * private file system, opened with synchronous access handles. It needs no
 * cross-origin isolation, unlike the "opfs" VFS, and it allows one connection
 * at a time: a second tab cannot open the pool while this one holds it.
 * Without OPFS the database lives in memory and is gone when the worker ends.
 *
 * The page chooses among the fixed statements in src/lab/audit-log.js and
 * supplies values to bind. It cannot send SQL.
 */
import sqlite3InitModule from '@sqlite.org/sqlite-wasm';
import { describe as facts, INDEX_SQL, insertRows, runQuery, SCHEMA } from '../lab/audit-log.js';

const POOL = { name: 'ph7x-lab-pool', directory: '.ph7x-lab-sqlite' };
const FILE = '/browser-lab.sqlite3';

let sqlite3 = null;
let pool = null;
let db = null;
let persistent = false;

const describe = () => ({ ...facts(db), persistent, vfs: persistent ? 'opfs-sahpool' : 'memory' });
const open = () => { if (!db) throw new Error('Open the database first'); return db; };

const handlers = {
  /** `memory: true` skips OPFS, so the same statements can be timed without persistence. */
  async open({ memory = false } = {}) {
    const t0 = performance.now();
    if (!sqlite3) sqlite3 = await sqlite3InitModule({ print: () => {}, printErr: () => {} });
    const t1 = performance.now();
    let reason = null;
    const opening = !db;
    if (!db && memory) reason = 'In memory, as requested';
    // #region opfs-or-memory
    if (!db && !memory) {
      try {
        // A pool that cannot open, held by another tab say, is left as it is: by default sqlite-wasm
        // answers that failure by trying to delete the pool's storage (preserveOnInitFailure, 3.55.0).
        pool = await sqlite3.installOpfsSAHPoolVfs({ ...POOL, clearOnInit: false, preserveOnInitFailure: true });
        db = new pool.OpfsSAHPoolDb(FILE);
        persistent = true;
      } catch (error) {
        // No OPFS, a private window that refuses it, or another tab holding the pool's handles.
        reason = String(error?.message ?? error);
        pool = null;
        persistent = false;
      }
    }
    if (!db) {
      db = new sqlite3.oo1.DB(':memory:', 'c');
      persistent = false;
    }
    // #endregion
    if (opening) {
      db.exec(SCHEMA);
      db.exec({ sql: "INSERT OR IGNORE INTO meta (key, value) VALUES ('created', ?)", bind: [new Date().toISOString()] });
    }
    const t2 = performance.now();
    return { ...describe(), version: sqlite3.version.libVersion, initMs: t1 - t0, openMs: t2 - t1, fallbackReason: reason };
  },

  async insert({ id, count }) {
    const t0 = performance.now();
    insertRows(open(), count, (done, total) => postMessage({ id, type: 'progress', done, total }));
    return { inserted: count, ms: performance.now() - t0, ...describe() };
  },

  async query({ name, values }) {
    return runQuery(open(), name, values);
  },

  async index({ create }) {
    const t0 = performance.now();
    open().exec(create ? INDEX_SQL.create : INDEX_SQL.drop);
    return { ms: performance.now() - t0, ...describe() };
  },

  async describe() {
    open();
    return describe();
  },

  async export() {
    const bytes = sqlite3.capi.sqlite3_js_db_export(open());
    return { bytes, transfer: [bytes.buffer] };
  },

  /** Close the database and delete every file this laboratory created in the origin private file system. */
  async wipe() {
    db?.close();
    db = null;
    let removed = false;
    if (pool) {
      removed = await pool.removeVfs();
      pool = null;
    } else if (navigator.storage?.getDirectory) {
      // The pool was never opened by this worker: remove a directory a previous visit left, if any.
      try {
        const root = await navigator.storage.getDirectory();
        await root.removeEntry(POOL.directory, { recursive: true });
        removed = true;
      } catch { /* nothing to remove */ }
    }
    persistent = false;
    return { removed };
  },
};

self.onmessage = async ({ data }) => {
  const { id, type } = data;
  try {
    const result = await handlers[type](data);
    const { transfer = [], ...rest } = result ?? {};
    postMessage({ id, type: 'result', ...rest }, transfer);
  } catch (error) {
    postMessage({ id, type: 'error', message: String(error?.message ?? error) });
  }
};
