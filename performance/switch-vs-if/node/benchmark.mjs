#!/usr/bin/env node
/** Reproduce the measurements in the pH7x switch/if article. No dependencies or network. */
import { performance } from "node:perf_hooks";
import { cpus } from "node:os";

const SIZE = 1 << 16;
const OPERATIONS = 1 << 22;
const WARMUPS = 3;
const ROUNDS = 9;
const labels = ["open", "close", "save", "delete", "pause", "resume", "retry", "skip"];

function ifNumber(value) {
  if (value === 0) return 1;
  else if (value === 1) return 2;
  else if (value === 2) return 3;
  else if (value === 3) return 4;
  else if (value === 4) return 5;
  else if (value === 5) return 6;
  else if (value === 6) return 7;
  else if (value === 7) return 8;
  return 0;
}

function switchNumber(value) {
  switch (value) {
    case 0: return 1;
    case 1: return 2;
    case 2: return 3;
    case 3: return 4;
    case 4: return 5;
    case 5: return 6;
    case 6: return 7;
    case 7: return 8;
    default: return 0;
  }
}

function ifString(value) {
  if (value === "open") return 1;
  else if (value === "close") return 2;
  else if (value === "save") return 3;
  else if (value === "delete") return 4;
  else if (value === "pause") return 5;
  else if (value === "resume") return 6;
  else if (value === "retry") return 7;
  else if (value === "skip") return 8;
  return 0;
}

function switchString(value) {
  switch (value) {
    case "open": return 1;
    case "close": return 2;
    case "save": return 3;
    case "delete": return 4;
    case "pause": return 5;
    case "resume": return 6;
    case "retry": return 7;
    case "skip": return 8;
    default: return 0;
  }
}

function assertEqual(a, b, values) {
  for (const value of values) {
    if (a(value) !== b(value)) throw new Error(`Different result for ${String(value)}`);
  }
}
assertEqual(ifNumber, switchNumber, [...Array(8).keys(), 99]);
assertEqual(ifString, switchString, [...labels, "unknown"]);

function makeInputs(kind, hotCase) {
  const values = new Array(SIZE);
  let state = 0x9e3779b9;
  for (let i = 0; i < SIZE; i++) {
    state ^= state << 13;
    state ^= state >>> 17;
    state ^= state << 5;
    const choice = (state >>> 16) & 31;
    const index = hotCase !== null && choice < 28 ? hotCase : choice === 31 ? 8 : choice & 7;
    values[i] = kind === "number" ? (index === 8 ? 99 : index) : (labels[index] ?? "unknown");
  }
  return values;
}

let consumed = 0;
function measure(fn, values) {
  let sum = 0;
  const start = performance.now();
  for (let i = 0; i < OPERATIONS; i++) sum += fn(values[i & (SIZE - 1)]);
  const elapsed = performance.now() - start;
  consumed += sum;
  return { elapsed, sum };
}

function median(values) {
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor(sorted.length / 2)];
}

function run(name, a, b, values) {
  const expected = values.reduce((sum, value) => sum + a(value), 0) * (OPERATIONS / SIZE);
  for (let i = 0; i < WARMUPS; i++) {
    if (measure(a, values).sum !== expected || measure(b, values).sum !== expected) throw new Error("Warm-up checksum mismatch");
  }
  const ifTimes = [], switchTimes = [];
  for (let i = 0; i < ROUNDS; i++) {
    const first = i % 2 ? [b, switchTimes] : [a, ifTimes];
    const second = i % 2 ? [a, ifTimes] : [b, switchTimes];
    for (const [fn, list] of [first, second]) {
      const { elapsed, sum } = measure(fn, values);
      if (sum !== expected) throw new Error("Measured checksum mismatch");
      list.push(elapsed * 1e6 / OPERATIONS);
    }
  }
  const nsIf = median(ifTimes), nsSwitch = median(switchTimes);
  return { workload: name, if_ns_per_lookup: +nsIf.toFixed(2), switch_ns_per_lookup: +nsSwitch.toFixed(2),
    switch_vs_if: +(nsIf / nsSwitch).toFixed(2), if_range: [+Math.min(...ifTimes).toFixed(2), +Math.max(...ifTimes).toFixed(2)],
    switch_range: [+Math.min(...switchTimes).toFixed(2), +Math.max(...switchTimes).toFixed(2)], checksum: expected };
}

const results = [
  run("number, mixed", ifNumber, switchNumber, makeInputs("number", null)),
  run("number, hot first case", ifNumber, switchNumber, makeInputs("number", 0)),
  run("number, hot last case", ifNumber, switchNumber, makeInputs("number", 7)),
  run("string, mixed", ifString, switchString, makeInputs("string", null)),
  run("string, hot first case", ifString, switchString, makeInputs("string", 0)),
  run("string, hot last case", ifString, switchString, makeInputs("string", 7)),
];

console.log(JSON.stringify({ node: process.version, v8: process.versions.v8, platform: process.platform,
  arch: process.arch, cpu: cpus()[0]?.model, operations_per_trial: OPERATIONS, warmups: WARMUPS,
  rounds: ROUNDS, input_size: SIZE, consumed, results }, null, 2));
