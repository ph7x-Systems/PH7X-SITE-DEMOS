// The SQLite laboratory's schema, generator and fixed queries, run against the
// same SQLite release in Node (its in-memory build; Node has no OPFS).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import sqlite3InitModule from '@sqlite.org/sqlite-wasm';
import { DEFAULT_PERSON, describe, INDEX_SQL, INSERT_COUNTS, insertRows, PEOPLE, QUERIES, row, runQuery, SCHEMA } from '../src/lab/audit-log.js';

const sqlite3 = await sqlite3InitModule({ print: () => {}, printErr: () => {} });

function fresh(count) {
  const db = new sqlite3.oo1.DB(':memory:', 'c');
  db.exec(SCHEMA);
  if (count) insertRows(db, count);
  return db;
}

test('rows are deterministic and plausible', () => {
  assert.deepEqual(row(41), row(41));
  assert.notDeepEqual(row(41), row(42));
  for (let n = 1; n < 5000; n++) {
    const [at, site, person, action, bytes] = row(n);
    assert.ok(at >= Date.UTC(2026, 0, 1) / 1000 && at < Date.UTC(2027, 0, 1) / 1000);
    assert.match(site, /^site-\d{2}$/);
    assert.match(person, /^person-\d{4}$/);
    assert.ok(['view', 'edit', 'share', 'download', 'delete'].includes(action));
    assert.ok(bytes >= 1024 && bytes <= 1024 * 64 * 16);
  }
});

test('inserts continue after the highest id and keep a running total', () => {
  const db = fresh(1000);
  insertRows(db, 500);
  assert.equal(describe(db).rows, 1500);
  assert.equal(db.selectValue('SELECT MAX(id) FROM events'), 1500);
  db.close();
});

test('insert limits are enforced before touching the database', () => {
  const db = fresh(0);
  assert.throws(() => insertRows(db, 0));
  assert.throws(() => insertRows(db, 500001));
  assert.throws(() => insertRows(db, 1.5));
  assert.equal(describe(db).rows, 0);
  db.close();
});

test('every fixed query runs and counts what it should', () => {
  const db = fresh(20000);
  const actions = runQuery(db, 'actions');
  assert.deepEqual(actions.columns, ['action', 'events', 'bytes']);
  assert.equal(actions.rows.reduce((n, r) => n + r[1], 0), 20000);
  assert.equal(runQuery(db, 'sites').rows.length, 10);
  const months = runQuery(db, 'months');
  assert.equal(months.rows.length, 12);
  assert.equal(months.rows.reduce((n, r) => n + r[1], 0), 20000);
  const person = row(7)[2];
  const result = runQuery(db, 'person', { person });
  assert.ok(result.rows.length >= 1);
  assert.ok(Object.keys(QUERIES).length === 4);
  db.close();
});

test('the person query only binds a generated identifier', () => {
  const db = fresh(10);
  for (const bad of ["' OR 1=1 --", 'person-1', '', 'person-12345']) {
    assert.throws(() => runQuery(db, 'person', { person: bad }), /Choose a person/);
  }
  assert.throws(() => runQuery(db, 'DROP TABLE events'), /Unknown query/);
  db.close();
});

test('the index changes the plan from a scan to a search', () => {
  const db = fresh(5000);
  const person = row(3)[2];
  assert.match(runQuery(db, 'person', { person }).plan.join(' '), /SCAN events/);
  db.exec(INDEX_SQL.create);
  assert.equal(describe(db).indexed, true);
  assert.match(runQuery(db, 'person', { person }).plan.join(' '), /SEARCH events USING INDEX events_person/);
  db.exec(INDEX_SQL.drop);
  assert.equal(describe(db).indexed, false);
  db.close();
});

test('an export is a valid SQLite file that reopens with the same rows', () => {
  const db = fresh(321);
  const bytes = sqlite3.capi.sqlite3_js_db_export(db);
  assert.equal(new TextDecoder().decode(bytes.subarray(0, 15)), 'SQLite format 3');
  const copy = new sqlite3.oo1.DB();
  const pointer = sqlite3.wasm.allocFromTypedArray(bytes);
  const rc = sqlite3.capi.sqlite3_deserialize(copy.pointer, 'main', pointer, bytes.length, bytes.length,
    sqlite3.capi.SQLITE_DESERIALIZE_FREEONCLOSE);
  assert.equal(rc, 0);
  assert.equal(copy.selectValue('SELECT COUNT(*) FROM events'), 321);
  copy.close();
  db.close();
});

test('every person a page offers has events in the smallest insert it offers', () => {
  const db = fresh(Math.min(...INSERT_COUNTS));
  try {
    assert.ok(PEOPLE.includes(DEFAULT_PERSON));
    for (const person of PEOPLE) {
      const r = runQuery(db, 'person', { person });
      assert.ok(r.total > 0, `${person} has no event in the first ${Math.min(...INSERT_COUNTS)} rows`);
    }
  } finally {
    db.close();
  }
});
