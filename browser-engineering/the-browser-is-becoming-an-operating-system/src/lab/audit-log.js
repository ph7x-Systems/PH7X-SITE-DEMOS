/**
 * The synthetic audit log the SQLite laboratory stores: who did what, on which
 * site, when, and how many bytes. Every value is generated from the row number,
 * so two browsers that insert the same count hold the same rows. None of it
 * describes a real person or organisation.
 *
 * The queries are fixed. A page may pick one and supply a person to bind; it
 * cannot send SQL of its own.
 */
const EPOCH = Date.UTC(2026, 0, 1) / 1000;
const YEAR = 365 * 86400;
const ACTIONS = ['view', 'view', 'view', 'view', 'view', 'view', 'view', 'view', 'view', 'view',
  'edit', 'edit', 'edit', 'edit', 'edit', 'share', 'share', 'download', 'download', 'delete'];

export const MAX_INSERT = 500000;
/** The row counts a page offers to insert. */
export const INSERT_COUNTS = Object.freeze([10000, 100000, 250000]);
/** People a page offers for the person query: each has events in the smallest insert offered. */
export const PEOPLE = Object.freeze(['person-0007', 'person-0108', 'person-1312', 'person-1999']);
export const DEFAULT_PERSON = 'person-0108';

export const SCHEMA = `
  CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
  CREATE TABLE IF NOT EXISTS events (
    id INTEGER PRIMARY KEY,
    at INTEGER NOT NULL,
    site TEXT NOT NULL,
    person TEXT NOT NULL,
    action TEXT NOT NULL,
    bytes INTEGER NOT NULL
  );`;

export const QUERIES = Object.freeze({
  actions: {
    label: 'Events and bytes by action',
    sql: 'SELECT action, COUNT(*) AS events, SUM(bytes) AS bytes FROM events GROUP BY action ORDER BY events DESC',
  },
  sites: {
    label: 'Ten sites sharing or downloading the most bytes',
    sql: "SELECT site, COUNT(*) AS events, SUM(bytes) AS bytes FROM events WHERE action IN ('share', 'download') GROUP BY site ORDER BY bytes DESC LIMIT 10",
  },
  months: {
    label: 'Events per month',
    sql: "SELECT strftime('%Y-%m', at, 'unixepoch') AS month, COUNT(*) AS events FROM events GROUP BY month ORDER BY month",
  },
  person: {
    label: 'The first 25 events of one person',
    sql: "SELECT datetime(at, 'unixepoch') AS at, site, action, bytes FROM events WHERE person = ? ORDER BY at LIMIT 25",
    params: ['person'],
  },
});

/** Row n of the log as [at, site, person, action, bytes]. */
export function row(n) {
  let s = (Math.imul(n + 1, 0x9e3779b1) ^ 0x85ebca6b) >>> 0 || 1;
  const next = () => { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; return s; };
  const at = EPOCH + (next() % YEAR);
  const site = 'site-' + String(1 + (next() % 40)).padStart(2, '0');
  const person = 'person-' + String(1 + (next() % 2000)).padStart(4, '0');
  const action = ACTIONS[next() % ACTIONS.length];
  const bytes = 1024 * (1 + (next() % 64)) * (1 + (next() % 16));
  return [at, site, person, action, bytes];
}

/** Insert `count` rows after the highest id in one transaction. */
export function insertRows(db, count, onProgress = () => {}) {
  if (!Number.isInteger(count) || count < 1 || count > MAX_INSERT) throw new Error(`Insert between 1 and ${MAX_INSERT.toLocaleString('en-US')} rows`);
  const start = db.selectValue('SELECT COALESCE(MAX(id), 0) FROM events');
  const statement = db.prepare('INSERT INTO events (id, at, site, person, action, bytes) VALUES (?, ?, ?, ?, ?, ?)');
  try {
    db.exec('BEGIN');
    for (let i = 1; i <= count; i++) {
      statement.bind([start + i, ...row(start + i)]).stepReset();
      if (i % 20000 === 0) onProgress(i, count);
    }
    db.exec('COMMIT');
  } catch (error) {
    if (db.isOpen()) db.exec('ROLLBACK');
    throw error;
  } finally {
    statement.finalize();
  }
}

/** Run one of QUERIES with its plan. Only a value shaped like a generated person id is bound. */
export function runQuery(db, name, values = {}) {
  const q = QUERIES[name];
  if (!q) throw new Error('Unknown query');
  const bind = (q.params ?? []).map((p) => {
    const v = String(values[p] ?? '');
    if (!/^person-\d{4}$/.test(v)) throw new Error('Choose a person from the list');
    return v;
  });
  const plan = db.exec({ sql: 'EXPLAIN QUERY PLAN ' + q.sql, bind, rowMode: 'object', returnValue: 'resultRows' }).map((r) => r.detail);
  const t0 = performance.now();
  const columns = [];
  const rows = db.exec({ sql: q.sql, bind, rowMode: 'array', returnValue: 'resultRows', columnNames: columns });
  const ms = performance.now() - t0;
  return { name, label: q.label, sql: q.sql, bind, columns, rows: rows.slice(0, 50), total: rows.length, ms, plan };
}

/** The facts the laboratory shows about the open database. */
export function describe(db) {
  const value = (sql) => db.selectValue(sql);
  return {
    rows: value('SELECT COUNT(*) FROM events') ?? 0,
    created: value("SELECT value FROM meta WHERE key = 'created'") ?? null,
    bytes: (value('PRAGMA page_count') ?? 0) * (value('PRAGMA page_size') ?? 0),
    indexed: Boolean(value("SELECT 1 FROM sqlite_master WHERE type = 'index' AND name = 'events_person'")),
  };
}

export const INDEX_SQL = { create: 'CREATE INDEX IF NOT EXISTS events_person ON events (person, at)', drop: 'DROP INDEX IF EXISTS events_person' };
