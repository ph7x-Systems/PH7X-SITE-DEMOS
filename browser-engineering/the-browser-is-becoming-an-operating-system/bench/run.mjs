/**
 * Run the bench in real browsers and keep every report.
 *
 *   node bench/run.mjs --browser chrome [--runs 3] [--samples 5] [--webgpu-flag]
 *   node bench/run.mjs --browser firefox
 *   node bench/run.mjs --browser webkit --playwright /path/to/node_modules/playwright
 *
 * Chrome and Firefox are the installed browsers, started as ordinary
 * processes with a new, empty profile each time: no automation protocol, no
 * extension, nothing between the page and the engine. The page posts its
 * report to this script's own server on 127.0.0.1 and the browser is closed.
 *
 * WebKit has no installed browser on Linux, so it is Playwright's WebKit
 * build, driven by Playwright. It is WebKit, not Safari: same engine, a
 * different browser around it, and its results are labelled that way.
 *
 * Every launch opens the ordinary page, then a second launch opens the
 * cross-origin isolated copy for the shared-memory suite. Reports are written
 * to results/raw/ with the machine and the browser version added.
 */
import { spawn, execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync, existsSync } from 'node:fs';
import { cpus, homedir, loadavg, release, totalmem, tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { ROOT, startServer } from './serve.mjs';

const args = process.argv.slice(2);
const option = (name, fallback = null) => {
  const i = args.indexOf(`--${name}`);
  return i >= 0 ? args[i + 1] : fallback;
};
const flag = (name) => args.includes(`--${name}`);

const browser = option('browser');
const runs = Number(option('runs', 3));
const firstRun = Number(option('run', 1));
const modes = (option('modes') ?? 'ordinary,isolated').split(',');
const samples = Number(option('samples', 5));
const port = Number(option('port', 8787));
const timeoutMs = Number(option('timeout', 20 * 60)) * 1000;
const webgpuFlag = flag('webgpu-flag');
const only = option('suites');
if (!['chrome', 'firefox', 'webkit'].includes(browser)) {
  console.error('Usage: node bench/run.mjs --browser chrome|firefox|webkit [--runs 3] [--run 1] [--samples 5] [--modes ordinary,isolated]\n'
    + '       [--suites a,b] [--webgpu-flag] [--chrome-flags "..."] [--playwright dir] [--webkit executable]');
  process.exit(2);
}

const read = (file) => { try { return readFileSync(file, 'utf8').trim(); } catch { return null; } };

function machine() {
  const os = Object.fromEntries((read('/etc/os-release') ?? '').split('\n').map((l) => l.split('=')).filter((p) => p.length === 2)
    .map(([k, v]) => [k, v.replace(/^"|"$/g, '')]));
  const supplies = (() => { try { return execFileSync('ls', ['/sys/class/power_supply'], { encoding: 'utf8' }).split('\n').filter(Boolean); } catch { return []; } })();
  const ac = supplies.map((s) => read(`/sys/class/power_supply/${s}/online`)).find((v) => v !== null);
  return {
    cpu: cpus()[0]?.model ?? null,
    logicalCpus: cpus().length,
    memoryGiB: Math.round(totalmem() / 2 ** 30),
    os: os.PRETTY_NAME ?? process.platform,
    kernel: release(),
    governor: read('/sys/devices/system/cpu/cpu0/cpufreq/scaling_governor'),
    energyPreference: read('/sys/devices/system/cpu/cpu0/cpufreq/energy_performance_preference'),
    onMains: ac === undefined ? null : ac === '1',
    node: process.version,
  };
}

function version(command, argv) {
  try { return execFileSync(command, argv, { encoding: 'utf8' }).trim(); } catch { return null; }
}

const pidsFor = (marker) => {
  try { return execFileSync('pgrep', ['-f', marker], { encoding: 'utf8' }).split('\n').filter(Boolean).map(Number); } catch { return []; }
};

/**
 * Wait for every process started with `marker` (its profile directory) to
 * end, then stop the rest. A snap's processes refuse signals from outside the
 * snap, so they are stopped from inside its confinement.
 */
async function stopProcesses(marker) {
  for (let i = 0; i < 20 && pidsFor(marker).length; i++) await new Promise((r) => setTimeout(r, 500));
  const left = pidsFor(marker);
  if (!left.length) return;
  const refused = left.filter((pid) => { try { process.kill(pid, 'SIGTERM'); return false; } catch { return true; } });
  if (refused.length && existsSync('/snap/bin/firefox')) {
    try { execFileSync('snap', ['run', '--shell', 'firefox', '-c', `kill ${refused.join(' ')}`]); } catch {}
  }
  for (let i = 0; i < 20 && pidsFor(marker).length; i++) await new Promise((r) => setTimeout(r, 500));
  if (pidsFor(marker).length) console.warn(`  processes still running for ${marker}: ${pidsFor(marker).join(' ')}`);
}

/** A launched browser: `close()` stops it and removes its profile. */
async function launch(url) {
  if (browser === 'chrome') {
    const profile = mkdtempSync(join(tmpdir(), 'ph7x-bench-chrome-'));
    const flags = ['--headless=new', `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
      '--disable-extensions', '--disable-background-networking', '--disable-sync', '--disable-component-update',
      ...(webgpuFlag ? ['--enable-unsafe-webgpu', '--enable-features=Vulkan'] : []),
      ...(option('chrome-flags') ?? '').split(' ').filter(Boolean)];
    const child = spawn(option('chrome', 'google-chrome'), [...flags, url], { stdio: 'ignore', detached: true });
    return {
      name: 'Google Chrome',
      version: version(option('chrome', 'google-chrome'), ['--version']),
      flags: flags.filter((f) => !f.startsWith('--user-data-dir')),
      close: async () => {
        try { process.kill(-child.pid, 'SIGTERM'); } catch {}
        await stopProcesses(profile);
        rmSync(profile, { recursive: true, force: true });
      },
    };
  }
  if (browser === 'firefox') {
    const executable = option('firefox', 'firefox');
    // The snap package can only read profiles inside its own directory.
    const base = existsSync('/snap/bin/firefox') ? join(homedir(), 'snap/firefox/common') : tmpdir();
    mkdirSync(base, { recursive: true });
    const profile = mkdtempSync(join(base, 'ph7x-bench-firefox-'));
    writeFileSync(join(profile, 'user.js'), [
      ['browser.shell.checkDefaultBrowser', false], ['browser.startup.homepage_override.mstone', '"ignore"'],
      ['startup.homepage_welcome_url', '""'], ['browser.aboutwelcome.enabled', false],
      ['datareporting.policy.dataSubmissionEnabled', false], ['datareporting.healthreport.uploadEnabled', false],
      ['toolkit.telemetry.reportingpolicy.firstRun', false], ['browser.tabs.warnOnClose', false],
      // Lets the bench page close its own window when the report is sent, which quits Firefox.
      ['dom.allow_scripts_to_close_windows', true],
    ].map(([k, v]) => `user_pref("${k}", ${v});`).join('\n'));
    const flags = ['--headless', '--no-remote'];
    const child = spawn(executable, [...flags, '--profile', profile, url], { stdio: 'ignore', detached: true });
    return {
      name: 'Mozilla Firefox',
      version: version(executable, ['--version']),
      flags,
      close: async () => {
        try { process.kill(-child.pid, 'SIGTERM'); } catch {}
        await stopProcesses(profile);
        rmSync(profile, { recursive: true, force: true });
      },
    };
  }
  const where = option('playwright');
  const playwright = where ? await import(pathToFileURL(join(where, 'index.mjs')).href) : await import('playwright');
  // A persistent profile, as a person's browser has: an ephemeral context has no origin private file system.
  const profile = mkdtempSync(join(tmpdir(), 'ph7x-bench-webkit-'));
  const context = await playwright.webkit.launchPersistentContext(profile, { executablePath: option('webkit') ?? undefined });
  const page = context.pages()[0] ?? await context.newPage();
  await page.goto(url);
  return {
    name: 'Playwright WebKit (not Safari)',
    version: context.browser()?.version() ?? playwright.webkit.name(),
    flags: ['headless', 'persistent profile'],
    close: async () => { await context.close(); rmSync(profile, { recursive: true, force: true }); },
  };
}

const date = new Date().toISOString().slice(0, 10);
const out = join(ROOT, 'results', 'raw', date);
mkdirSync(out, { recursive: true });
const host = machine();

let waiting = null;
const server = await startServer({ port, onReport: (report) => waiting?.(report) });

try {
  for (let run = firstRun; run < firstRun + runs; run++) {
    for (const mode of modes) {
      const suites = mode === 'isolated' ? ['capabilities', 'shared'] : (only ?? 'capabilities,responsiveness,messaging,compute,gpu,sqlite,image').split(',');
      const prefix = mode === 'isolated' ? '/isolated' : '';
      const url = `http://127.0.0.1:${port}${prefix}/bench/?autorun=1&close=1&report=${prefix}/results&samples=${samples}&suites=${suites.join(',')}&label=${browser}-${mode}-${run}`;
      const received = new Promise((resolve, reject) => {
        waiting = resolve;
        setTimeout(() => reject(new Error(`No report within ${timeoutMs / 1000} s`)), timeoutMs).unref();
      });
      const started = Date.now();
      const loadBefore = loadavg()[0];
      const instance = await launch(url);
      console.log(`${instance.name} ${instance.version ?? ''}: run ${run}, ${mode}`);
      try {
        const report = await received;
        const file = join(out, `${browser}${webgpuFlag ? '-webgpu-flag' : ''}-${mode}-${run}.json`);
        writeFileSync(file, JSON.stringify({
          ...report,
          launcher: {
            browser, name: instance.name, version: instance.version, flags: instance.flags, run, mode,
            wallSeconds: (Date.now() - started) / 1000, loadAverage1m: { before: loadBefore, after: loadavg()[0] },
          },
          machine: host,
        }, null, 1) + '\n');
        const failed = Object.keys(report.errors ?? {});
        console.log(`  written ${file}${failed.length ? `; failed: ${failed.join(', ')}` : ''}`);
      } finally {
        await instance.close();
        await new Promise((r) => setTimeout(r, 3000));
      }
    }
  }
} finally {
  server.close();
  server.closeAllConnections();
}
