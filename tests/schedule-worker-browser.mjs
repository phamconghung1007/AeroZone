import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { openScheduleObserver } from './schedule-live-browser.mjs';

const origin = new URL(process.env.AEROZONE_BROWSER_ORIGIN);
assert.equal(origin.protocol, 'https:');
assert.equal(origin.hostname, 'localhost');
const artifacts = resolve(process.env.AEROZONE_BROWSER_WORKSPACE);
const profile = await mkdtemp(join(artifacts, 'chrome-worker-'));
const chrome = process.env.AEROZONE_CHROME_PATH ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe';
const child = spawn(chrome, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'],
    { windowsHide: true, stdio: 'ignore' });
let watcher;
let reader;
let chromeError;
child.on('error', error => { chromeError = error; });
try {
    let devTools;
    for (let attempt = 0; !devTools && attempt < 120; attempt++) {
        if (chromeError) throw chromeError;
        try { devTools = await readFile(join(profile, 'DevToolsActivePort'), 'utf8'); } catch { await delay(50); }
    }
    assert.ok(devTools, 'Chrome did not expose DevTools');
    const [port, browserPath] = devTools.split(/\r?\n/);
    const endpoint = `ws://127.0.0.1:${port}${browserPath}`;
    [watcher, reader] = await Promise.all([openScheduleObserver(endpoint, origin, process.env.AEROZONE_BROWSER_FIXTURE_PASSWORD),
        openScheduleObserver(endpoint, origin, process.env.AEROZONE_BROWSER_FIXTURE_PASSWORD)]);
    const expiry = process.env.AEROZONE_BROWSER_WORKER_EXPIRY;
    const noShow = process.env.AEROZONE_BROWSER_WORKER_NOSHOW;
    const hasCode = (code, status) => `[...document.querySelectorAll('.status-${status}')].some(node => node.textContent.includes(${JSON.stringify(code)}))`;
    await watcher.waitFor(hasCode(expiry, 'Pending'));
    await watcher.waitFor(hasCode(noShow, 'Confirmed'));
    const day = process.env.AEROZONE_BROWSER_CHECKIN_DATE;
    const branch = Number(process.env.AEROZONE_BROWSER_BRANCH);
    const route = `/api/schedule?branchId=${branch}&date=${day}`;
    const initial = await reader.evaluate(`fetch(${JSON.stringify(route)}).then(async response => ({ date: (await response.json()).serverNow, observed: Date.now() }))`);
    const due = initial.observed + (Date.parse(`${day}T21:30:00+07:00`) - Date.parse(initial.date));
    assert.ok(Number.isFinite(due));
    const committed = reader.waitFor(`(async () => {
        const requestStarted = Date.now();
        const response = await fetch(${JSON.stringify(route)});
        const result = await response.json();
        const finished = !result.bookings.some(x => x.code === ${JSON.stringify(expiry)}) &&
            result.bookings.some(x => x.code === ${JSON.stringify(noShow)} && x.status === 'NoShow');
        if (!finished) window.lastBeforeWorkerQuery = requestStarted;
        return finished;
    })()`, 120000, 400);
    const expiryRendered = watcher.waitFor(`!(${hasCode(expiry, 'Pending')})`, 120000);
    const noShowRendered = watcher.waitFor(hasCode(noShow, 'NoShow'), 120000);
    const [observed, expiredAt, noShowAt] = await Promise.all([committed, expiryRendered, noShowRendered]);
    const lastBefore = await reader.evaluate('lastBeforeWorkerQuery');
    assert.ok(Number.isFinite(lastBefore));
    assert.ok(observed - due <= 120000);
    assert.ok(expiredAt - lastBefore <= 2000);
    assert.ok(noShowAt - lastBefore <= 2000);
    console.log(`AZ-020 real 60-second worker, trusted HTTPS and two contexts; due-to-committed-API=${observed - due}ms; expiry-render-upper-bound=${expiredAt - lastBefore}ms; NoShow-render-upper-bound=${noShowAt - lastBefore}ms`);
} finally {
    await Promise.allSettled([watcher?.close(), reader?.close()]);
    if (child.exitCode === null && !chromeError) child.kill();
    assert.equal(dirname(profile), artifacts);
    await rm(profile, { recursive: true, force: true, maxRetries: 8, retryDelay: 120 });
}
