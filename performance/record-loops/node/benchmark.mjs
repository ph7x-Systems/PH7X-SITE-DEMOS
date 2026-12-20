import { performance, PerformanceObserver } from 'node:perf_hooks';
import { setImmediate } from 'node:timers/promises';

function indexedNumbers(rows) {
    let total = 0;
    for (let i = 0; i < rows.length; i++)
        if (rows[i] > 500) total += rows[i];
    return total;
}

function eachNumber(rows) {
    let total = 0;
    for (const amount of rows)
        if (amount > 500) total += amount;
    return total;
}

function callbackNumbers(rows) {
    let total = 0;
    rows.forEach(amount => { if (amount > 500) total += amount; });
    return total;
}

function reduceNumbers(rows) {
    return rows.reduce((total, x) => x > 500 ? total + x : total, 0);
}

function filterNumbers(rows) {
    return rows.filter(x => x > 500).reduce((total, x) => total + x, 0);
}

function indexedInvoices(rows) {
    let total = 0;
    for (let i = 0; i < rows.length; i++) {
        const amount = rows[i].details.cents;
        if (amount > 500) total += amount;
    }
    return total;
}

function eachInvoice(rows) {
    let total = 0;
    for (const row of rows)
        if (row.details.cents > 500) total += row.details.cents;
    return total;
}

function callbackInvoices(rows) {
    let total = 0;
    rows.forEach(row => { if (row.details.cents > 500) total += row.details.cents; });
    return total;
}

function reduceInvoices(rows) {
    return rows.reduce((total, row) =>
        row.details.cents > 500 ? total + row.details.cents : total, 0);
}

function filterInvoices(rows) {
    return rows.filter(row => row.details.cents > 500)
        .reduce((total, row) => total + row.details.cents, 0);
}

function shuffle(data) {
    let state = 42;
    for (let i = data.length - 1; i > 0; i--) {
        state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
        const j = Math.floor(state * (i + 1) / 4294967296);
        [data[i], data[j]] = [data[j], data[i]];
    }
}

const cases = [];
const events = [];
const observer = new PerformanceObserver(list => {
    for (const gc of list.getEntries()) events.push(gc.startTime);
});
observer.observe({ entryTypes: ['gc'] });

function measure(rows, shape, order, expected, methods) {
    if (process.argv.includes('--check')) {
        for (const method of methods)
            if (method(rows) !== expected) throw Error('Incorrect sum');
        return;
    }
    const repeats = 1000000 / rows.length;
    const samples = [];
    for (let round = -5; round < 10; round++) {
        for (let k = 0; k < methods.length; k++) {
            const index = (round + 5 + k) % methods.length;
            const method = methods[index];
            let check = 0;
            const heap = process.memoryUsage().heapUsed;
            const start = performance.now();
            for (let i = 0; i < repeats; i++) check += method(rows);
            const end = performance.now();
            const heapDelta = process.memoryUsage().heapUsed - heap;
            if (check !== expected * repeats) throw Error('Incorrect sum');
            if (round >= 0) samples.push({ round, index, ns: (end - start) * 1e6, heapDelta, check, start, end });
        }
    }
    cases.push({ shape, order, size: rows.length, repeats, expected, samples });
}

for (const n of [10, 100, 1000, 100000, 1000000]) {
    const amounts = [];
    for (let i = 0; i < n; i++) amounts.push(Math.floor(1000 * i / n) + 1);
    let invoices = amounts.map((cents, id) => ({ id, details: { cents, region: id % 8 } }));
    const expected = amounts.reduce((sum, x) => sum + (x > 500 ? x : 0), 0);
    for (const order of ['sorted', 'shuffled', 'rebuilt']) {
        if (order === 'shuffled') { shuffle(amounts); shuffle(invoices); }
        if (order === 'rebuilt')
            invoices = invoices.map(({ id, details }) => ({ id, details: { cents: details.cents, region: details.region } }));
        for (let i = 0; i < n; i++)
            if (invoices[i].details.cents !== amounts[i]) throw Error('Input mismatch');
        if (order !== 'rebuilt') measure(amounts, 'numbers', order, expected,
            [indexedNumbers, eachNumber, callbackNumbers, reduceNumbers, filterNumbers]);
        measure(invoices, 'invoices', order, expected,
            [indexedInvoices, eachInvoice, callbackInvoices, reduceInvoices, filterInvoices]);
        await setImmediate();
    }
}
await setImmediate();
observer.disconnect();
for (const row of cases) {
    for (const sample of row.samples) {
        sample.collections = events.filter(t => t >= sample.start && t < sample.end).length;
        delete sample.start;
        delete sample.end;
    }
}
console.log(JSON.stringify({ runtime: process.version, v8: process.versions.v8,
    methods: ['for', 'for...of', 'forEach', 'reduce', 'filter + reduce'], cases }));
