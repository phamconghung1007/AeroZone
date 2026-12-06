import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';

export async function openScheduleObserver(url, origin, password) {
    const socket = new WebSocket(url);
    await new Promise((resolve, reject) => {
        socket.addEventListener('open', resolve, { once: true });
        socket.addEventListener('error', reject, { once: true });
    });
    const pending = new Map();
    let sequence = 0;
    let observedSocket = false;
    const requests = [];
    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.method === 'Network.webSocketCreated' && new URL(message.params.url).pathname === '/hubs/schedule')
            observedSocket = true;
        if (message.method === 'Network.responseReceived') {
            const { url, status } = message.params.response;
            const path = new URL(url).pathname;
            if (path.startsWith('/hubs/') || path.includes('signalr') || path.includes('schedule-live')) requests.push({ path, status });
        }
        if (!pending.has(message.id)) return;
        const { resolve, reject, timeout } = pending.get(message.id);
        pending.delete(message.id);
        clearTimeout(timeout);
        if (message.error) reject(new Error(message.error.message));
        else resolve(message.result);
    });
    const send = (method, params = {}, sessionId) => new Promise((resolve, reject) => {
        const id = ++sequence;
        const timeout = setTimeout(() => { pending.delete(id); reject(new Error(`Chrome did not finish ${method}`)); }, 8000);
        pending.set(id, { resolve, reject, timeout });
        socket.send(JSON.stringify({ id, method, params, sessionId }));
    });
    try {
    const { browserContextId } = await send('Target.createBrowserContext', { disposeOnDetach: true });
    const { targetId } = await send('Target.createTarget', { url: 'about:blank', browserContextId, newWindow: true });
    const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
    const command = (method, params) => send(method, params, sessionId);
    const evaluate = async expression => {
        const result = await command('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
        if (result.exceptionDetails) throw new Error(result.exceptionDetails.text);
        return result.result.value;
    };
    async function waitFor(expression, timeout = 12000, interval = 35) {
        const deadline = performance.now() + timeout;
        do {
            try { if (await evaluate(expression)) return Date.now(); } catch { /* navigation replaces the script context */ }
            await delay(interval);
        } while (performance.now() < deadline);
        throw new Error(`Observer did not see ${expression}`);
    }
    const navigate = async path => {
        const document = await command('Page.navigate', { url: new URL(path, origin).href });
        assert.ok(!document.errorText, document.errorText);
    };
    await command('Page.enable');
    await command('Network.enable');
    await command('Page.addScriptToEvaluateOnNewDocument', { source: `
        window.scheduleSockets = [];
        window.scheduleCsp = [];
        window.scheduleErrors = [];
        addEventListener('securitypolicyviolation', event => scheduleCsp.push(event.violatedDirective));
        addEventListener('error', event => scheduleErrors.push(event.message));
        window.WebSocket = class extends WebSocket {
            constructor(...args) {
                super(...args);
                if (new URL(args[0], location.href).pathname === '/hubs/schedule') scheduleSockets.push(this);
            }
        };` });
    await command('Emulation.setDeviceMetricsOverride', { width: 820, height: 900, deviceScaleFactor: 1, mobile: false });
    await navigate('/account/login');
    await waitFor(`document.querySelector('input[name=Identifier]')`);
    await evaluate(`(() => {
        const name = document.querySelector('input[name=Identifier]');
        name.value = 'staff1_2';
        name.form.querySelector('input[type=password]').value = ${JSON.stringify(password)};
        name.form.requestSubmit();
    })()`);
    try {
        await waitFor(`location.pathname === '/ops/schedule' && document.querySelector('[data-schedule-offline]')?.hidden &&
            scheduleSockets.some(s => s.readyState === WebSocket.OPEN)`);
    } catch (error) {
        const state = await evaluate(`({ path: location.pathname, signalR: typeof signalR, browserHook: !!window.scheduleSockets,
            sockets: window.scheduleSockets?.map(x=>x.readyState), csp: window.scheduleCsp, errors: window.scheduleErrors,
            banner: document.querySelector('[data-schedule-offline]')?.hidden })`);
        throw new Error(`${error.message} · ${JSON.stringify({ state, requests })}`);
    }
    assert.equal(observedSocket, true, 'Schedule observer connected over a real WebSocket');
    return {
        command, evaluate, waitFor,
        async date(day) {
            await evaluate(`(() => { const input = document.querySelector('[data-schedule-date]'); input.value = ${JSON.stringify(day)};
                input.dispatchEvent(new Event('change', { bubbles: true })); })()`);
            await waitFor(`document.querySelector('[data-schedule-date]').value === ${JSON.stringify(day)} && !document.querySelector('[data-schedule-scroll]').hidden`);
        },
        async verifyFallback() {
            await command('Network.setBlockedURLs', { urls: ['*hubs/schedule*'] });
            const start = await evaluate(`(() => {
                const original = window.fetch;
                window.schedulePolls = [];
                window.fetch = (...args) => {
                    if (String(args[0]).startsWith('/api/schedule?')) schedulePolls.push(Date.now());
                    return original(...args);
                };
                for (const connection of scheduleSockets) connection.close();
                return Date.now();
            })()`);
            await waitFor("!document.querySelector('[data-schedule-offline]').hidden");
            await waitFor('schedulePolls.length > 0', 22000);
            const first = await evaluate('schedulePolls[0]');
            assert.ok(first - start >= 14000 && first - start <= 21000, 'Observed initial 15-second fallback poll');
            await command('Network.setBlockedURLs', { urls: [] });
            const enabled = Date.now();
            await waitFor("document.querySelector('[data-schedule-offline]').hidden && scheduleSockets.some(s => s.readyState === WebSocket.OPEN)", 35000);
            await waitFor('schedulePolls.length >= 2');
            return { pollMs: first - start, reconnectMs: Date.now() - enabled };
        },
        async close() {
            try { await send('Target.disposeBrowserContext', { browserContextId }); }
            finally { socket.close(); }
        }
    };
    } catch (error) {
        socket.close();
        throw error;
    }
}
