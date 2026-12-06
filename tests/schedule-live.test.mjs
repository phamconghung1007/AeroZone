import assert from 'node:assert/strict';
import test from 'node:test';
import { matchesSchedule, mountScheduleLive } from '../src/AeroZone.Web/wwwroot/js/schedule-live.mjs';

test('invalidations match current branch and day, including branch-wide changes', () => {
    assert.equal(matchesSchedule({ branchId: 4, day: '2026-12-06' }, 4, '2026-12-06'), true);
    assert.equal(matchesSchedule({ branchId: 4, day: null }, 4, '2026-12-06'), true);
    assert.equal(matchesSchedule({ branchId: 3, day: '2026-12-06' }, 4, '2026-12-06'), false);
    assert.equal(matchesSchedule({ branchId: 4, day: '2026-12-07' }, 4, '2026-12-06'), false);
});

test('one fallback loop, reconnect resubscribes, and a stale branch event cannot refresh', async () => {
    const root = new EventTarget();
    root.dataset = { branch: '4' };
    root.ownerDocument = Object.assign(new EventTarget(), { hidden: false });
    const select = Object.assign(new EventTarget(), { value: '4' });
    const banner = { hidden: true };
    const date = { value: '2026-12-06' };
    root.querySelector = key => ({ '[data-branch-select]': select, '[data-schedule-date]': date, '[data-schedule-offline]': banner })[key];
    let id = 0;
    const intervals = new Map();
    const timeouts = new Map();
    const environment = Object.assign(new EventTarget(), {
        setInterval: callback => { intervals.set(++id, callback); return id; }, clearInterval: handle => intervals.delete(handle),
        setTimeout: callback => { timeouts.set(++id, callback); return id; }, clearTimeout: handle => timeouts.delete(handle)
    });
    const callbacks = {};
    const joins = [];
    let attempts = 0;
    const connection = {
        state: 'Disconnected',
        async start() { if (++attempts === 1) throw new Error('fixture offline'); this.state = 'Connected'; },
        async invoke(_, branch) { joins.push(branch); },
        async stop() { this.state = 'Disconnected'; callbacks.close(); },
        on(_, callback) { callbacks.signal = callback; },
        onreconnecting(callback) { callbacks.reconnecting = callback; },
        onreconnected(callback) { callbacks.reconnected = callback; },
        onclose(callback) { callbacks.close = callback; }
    };
    let refreshes = 0;
    root.addEventListener('aerozone:schedule-live-refresh', () => refreshes++);
    const flush = () => new Promise(resolve => setImmediate(resolve));
    mountScheduleLive(root, connection, environment);
    await flush();
    assert.equal(intervals.size, 1);
    assert.equal(banner.hidden, false);
    intervals.values().next().value();
    await flush();
    assert.equal(intervals.size, 0);
    assert.deepEqual(joins, [4]);
    assert.equal(refreshes, 2);
    callbacks.signal({ branchId: 4, day: date.value });
    callbacks.signal({ branchId: 4, day: date.value });
    assert.equal(timeouts.size, 1);
    select.value = '5';
    select.dispatchEvent(new Event('change'));
    await flush();
    timeouts.values().next().value();
    assert.equal(refreshes, 3);
    assert.deepEqual(joins, [4, 5]);
    callbacks.reconnecting();
    callbacks.reconnecting();
    assert.equal(intervals.size, 1);
    callbacks.reconnected();
    await flush();
    assert.equal(intervals.size, 0);
    assert.deepEqual(joins, [4, 5, 5]);
    const beforeVisibility = refreshes;
    root.ownerDocument.hidden = true;
    root.ownerDocument.dispatchEvent(new Event('visibilitychange'));
    callbacks.signal({ branchId: 5, day: date.value });
    assert.equal(refreshes, beforeVisibility);
    root.ownerDocument.hidden = false;
    root.ownerDocument.dispatchEvent(new Event('visibilitychange'));
    await flush();
    assert.equal(refreshes, beforeVisibility + 1);
    assert.deepEqual(joins, [4, 5, 5]);
    root.dispatchEvent(new Event('aerozone:schedule-denied'));
    assert.equal(intervals.size, 0);
});
