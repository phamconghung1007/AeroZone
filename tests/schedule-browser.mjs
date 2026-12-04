import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { dirname, join, resolve } from "node:path";
import { setTimeout as delay } from "node:timers/promises";

const origin = new URL(process.env.AEROZONE_BROWSER_ORIGIN);
assert.equal(origin.protocol, "https:");
assert.equal(origin.hostname, "localhost");
const artifacts = resolve(process.env.AEROZONE_BROWSER_WORKSPACE);
const profile = await mkdtemp(join(artifacts, "chrome-"));
const chrome = process.env.AEROZONE_CHROME_PATH ?? "C:/Program Files/Google/Chrome/Application/chrome.exe";
const child = spawn(chrome, ["--headless=new", "--remote-debugging-port=0", `--user-data-dir=${profile}`, "about:blank"],
    { windowsHide: true, stdio: "ignore" });
let chromeError;
child.on("error", error => { chromeError = error; });
let socket;
let command;

async function until(read, check, label) {
    const stop = performance.now() + 12000;
    do {
        if (chromeError) throw chromeError;
        if (child.exitCode !== null) throw new Error("Chrome exited");
        let value;
        try { value = await read(); } catch { /* Navigation can discard the execution context. */ }
        if (check(value)) return value;
        await delay(60);
    } while (performance.now() < stop);
    throw new Error(label);
}

try {
    const [port] = (await until(() => readFile(join(profile, "DevToolsActivePort"), "utf8"), Boolean,
        "Chrome did not expose its temporary DevTools socket")).split(/\r?\n/);
    const [page] = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    socket = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((accept, reject) => {
        socket.addEventListener("open", accept, { once: true });
        socket.addEventListener("error", reject, { once: true });
    });
    const pending = new Map();
    const exceptions = [];
    let sequence = 0;
    socket.addEventListener("message", event => {
        const data = JSON.parse(event.data);
        if (data.method === "Runtime.exceptionThrown") exceptions.push(data.params.exceptionDetails.text);
        if (data.method === "Runtime.consoleAPICalled" && data.params.type === "error") exceptions.push("console.error");
        const callback = pending.get(data.id);
        if (!callback) return;
        pending.delete(data.id);
        if (data.error) callback.reject(new Error(data.error.message));
        else callback.accept(data.result);
    });
    command = (method, params = {}) => new Promise((accept, reject) => {
        const id = ++sequence;
        pending.set(id, { accept, reject });
        socket.send(JSON.stringify({ id, method, params }));
    });
    await command("Page.enable");
    await command("Runtime.enable");
    await command("Network.enable");
    await command("Emulation.setTimezoneOverride", { timezoneId: "America/Los_Angeles" });
    await command("Page.addScriptToEvaluateOnNewDocument", {
        source: "window.cspViolations = []; addEventListener('securitypolicyviolation', event => cspViolations.push(event.violatedDirective));"
    });
    const evaluate = async expression => {
        const result = await command("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
        if (result.exceptionDetails) throw new Error(result.exceptionDetails.text);
        return result.result.value;
    };
    const waitFor = expression => until(() => evaluate(expression), Boolean, expression);
    const path = () => evaluate("location.pathname");
    async function navigate(route, expected = route) {
        const loaded = await command("Page.navigate", { url: new URL(route, origin).href });
        assert.ok(!loaded.errorText, loaded.errorText);
        await until(path, result => result === expected, `Expected ${expected}`);
    }
    async function viewport(width) {
        await command("Emulation.setDeviceMetricsOverride", { width, height: 900, deviceScaleFactor: 1, mobile: false });
    }
    async function screenshot(name) {
        const capture = await command("Page.captureScreenshot", { format: "png", fromSurface: true });
        await writeFile(join(artifacts, name), Buffer.from(capture.data, "base64"));
    }
    async function key(key, codeValue) {
        await command("Input.dispatchKeyEvent", {
            type: "keyDown", key, code: key, windowsVirtualKeyCode: codeValue,
            ...(key === "Enter" ? { text: "\r", unmodifiedText: "\r" } : {})
        });
        await command("Input.dispatchKeyEvent", { type: "keyUp", key, code: key, windowsVirtualKeyCode: codeValue });
    }
    const branch = Number(process.env.AEROZONE_BROWSER_BRANCH);
    const foreign = Number(process.env.AEROZONE_BROWSER_FOREIGN_BRANCH);
    const foreignPanel = `/ops/bookings/${Number(process.env.AEROZONE_BROWSER_FOREIGN_BOOKING)}/panel`;
    const api = (id) => `/api/schedule?branchId=${id}&date=2026-12-04`;
    const status = (url) => evaluate(`fetch(${JSON.stringify(url)},{cache:'no-store'}).then(r => r.status)`);
    async function login(user) {
        await command("Network.clearBrowserCookies");
        await navigate("/account/login");
        await waitFor("document.querySelector('input[name=Identifier]')");
        const identifier = JSON.stringify(user);
        const password = JSON.stringify(process.env.AEROZONE_BROWSER_FIXTURE_PASSWORD);
        await evaluate(`(() => {
            const login = document.querySelector('input[name=Identifier]');
            login.value = ${identifier};
            login.form.querySelector('input[type=password]').value = ${password};
            login.form.requestSubmit();
            return true;
        })()`);
        const expected = user === "customer1" ? "/portal/search" : "/ops/schedule";
        await until(path, result => result === expected, `Login did not open ${expected}`);
    }

    await viewport(1280);
    await navigate("/ops/schedule", "/account/login");
    assert.equal(await status(api(branch)), 401);
    await login("admin");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
    assert.equal(await evaluate("Intl.DateTimeFormat().resolvedOptions().timeZone"), "America/Los_Angeles");
    assert.equal(await evaluate("document.querySelector('[data-schedule-date]').value"), "2026-12-04");
    assert.equal(await evaluate("document.querySelectorAll('.schedule-head:not(.schedule-corner)').length"), 6);
    assert.equal(await evaluate("document.querySelectorAll('.schedule-time').length"), 37);
    assert.equal(await evaluate("getComputedStyle(document.querySelector('[data-schedule-grid]')).gridTemplateRows.split(' ').length"), 38);
    assert.equal(await evaluate("document.querySelectorAll('.schedule-booking img').length"), 0);
    assert.equal(await evaluate("typeof window.injected"), "undefined");
    assert.ok(await evaluate("document.querySelector('.schedule-booking').textContent.includes('<img')"));
    assert.equal(await evaluate("[...document.querySelectorAll('.schedule-grid button')].filter(x => x.tabIndex === 0).length"), 1);
    assert.ok(await evaluate("document.querySelectorAll('.schedule-past').length > 0"));
    assert.ok(await evaluate(`(() => {
        const buttons = [...document.querySelectorAll('.schedule-grid button')];
        const merged = buttons.find(button => button.style.gridRowEnd === 'span 4');
        if (!merged || document.querySelector('button.schedule-past')) return false;
        const start = Number(merged.style.gridRowStart);
        return !buttons.some(button => button.style.gridColumnStart === merged.style.gridColumnStart &&
            Number(button.style.gridRowStart) > start && Number(button.style.gridRowStart) < start + 4);
    })()`));
    const colors = await evaluate(`[...document.querySelectorAll('.schedule-legend li')].map(item => {
        const style = getComputedStyle(item);
        const rgb = value => value.match(/\\d+/g).map(Number);
        const luminance = value => rgb(value).map(channel => {
            const n = channel / 255;
            return n <= .04045 ? n / 12.92 : ((n + .055) / 1.055) ** 2.4;
        }).reduce((sum, channel, index) => sum + channel * [.2126, .7152, .0722][index], 0);
        const [high, low] = [luminance(style.backgroundColor), luminance(style.color)].sort((a, b) => b - a);
        return { background: rgb(style.backgroundColor), contrast: (high + .05) / (low + .05) };
    })`);
    assert.deepEqual(colors.map(entry => entry.background), [[245, 158, 11], [37, 99, 235], [16, 185, 129], [107, 114, 128], [239, 68, 68]]);
    assert.ok(colors.every(entry => entry.contrast >= 4.5));
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("operations-desktop.png");

    await evaluate("document.querySelector('.schedule-booking').focus()");
    await key("Enter", 13);
    try {
        await waitFor("Boolean(document.querySelector('[data-panel-body] dl'))");
    } catch (error) {
        const state = await evaluate("({open: document.querySelector('[data-schedule-panel]').open, active: document.activeElement.tagName, panel: document.querySelector('[data-panel-body]').textContent})");
        throw new Error(`${error.message}: ${JSON.stringify(state)}`);
    }
    assert.ok(await evaluate("document.querySelector('[data-schedule-panel]').textContent.includes('Đang chờ hoàn')"));
    await screenshot("booking-panel.png");
    await key("Escape", 27);
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.activeElement.classList.contains('schedule-booking')");
    await key("ArrowDown", 40);
    assert.ok(await evaluate("document.activeElement.matches('.schedule-booking,.schedule-slot')"));
    await evaluate("document.querySelector('button.schedule-slot').focus()");
    await key("Enter", 13);
    await waitFor("document.querySelector('[data-schedule-panel]').open");
    assert.ok(await evaluate("document.querySelector('[data-panel-body]').textContent.includes('Form đặt sân')"));
    await key("Escape", 27);
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.activeElement.classList.contains('schedule-slot')");
    await evaluate("document.querySelector('[data-schedule-date]').focus()");
    await key("ArrowRight", 39);
    assert.equal(await evaluate("document.querySelector('[data-schedule-date]').value"), "2026-12-04");

    await evaluate("window.originalSchedule = true; document.querySelectorAll('[data-date-step]')[1].click()");
    await waitFor("document.querySelector('[data-schedule-date]').value === '2026-12-05' && !document.querySelector('[data-schedule-scroll]').hidden");
    assert.equal(await evaluate("window.originalSchedule"), true);
    assert.equal(await evaluate("document.querySelectorAll('.schedule-past').length"), 0);
    await evaluate("document.querySelector('[data-schedule-today]').click()");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
    await evaluate("document.querySelector('.schedule-booking').click()");
    await waitFor("document.querySelector('[data-panel-body] dl')");
    await evaluate(`window.beforeResume = document.querySelector('.schedule-booking');
        document.dispatchEvent(new Event('visibilitychange'))`);
    await waitFor(`!document.querySelector('[data-schedule-panel]').open &&
        document.querySelectorAll('.schedule-booking').length === 7 &&
        document.querySelector('.schedule-booking') !== window.beforeResume`);

    for (const width of [820, 390]) {
        await viewport(width);
        assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
        await evaluate("document.querySelector('[data-schedule-scroll]').scrollTo(100, 200)");
        const sticky = await evaluate(`(() => {
            const scroller = document.querySelector('[data-schedule-scroll]');
            const box = scroller.getBoundingClientRect();
            const corner = document.querySelector('.schedule-corner').getBoundingClientRect();
            return scroller.scrollLeft > 0 && scroller.scrollTop > 0 &&
                Math.abs(corner.left - box.left - 1) < 2 && Math.abs(corner.top - box.top - 1) < 2;
        })()`);
        assert.equal(sticky, true, `Sticky headers at width ${width}`);
        await screenshot(width === 820 ? "operations-tablet.png" : "operations-mobile.png");
    }

    const selectBranch = id => evaluate(`(() => {
        const select = document.querySelector('[data-branch-select]');
        select.value = '${id}';
        select.dispatchEvent(new Event('change'));
    })()`);
    await selectBranch(foreign);
    await waitFor("document.querySelectorAll('.schedule-booking').length === 1");
    await selectBranch(Number(process.env.AEROZONE_BROWSER_EMPTY_BRANCH));
    await waitFor("document.querySelector('[data-schedule-message]').textContent.includes('chưa có sân')");
    assert.ok(await evaluate("document.querySelector('[data-schedule-scroll]').hidden"));
    await selectBranch(branch);
    await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
    await command("Network.setBlockedURLs", { urls: ["*/api/schedule?*"] });
    await evaluate("document.querySelector('[data-schedule-refresh]').click()");
    await waitFor("!document.querySelector('[data-schedule-error]').hidden");
    assert.ok(await evaluate("document.querySelector('[data-schedule-scroll]').hidden"));
    await command("Network.setBlockedURLs", { urls: [] });
    await evaluate("document.querySelector('[data-schedule-refresh]').click()");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
    assert.deepEqual(await evaluate("window.cspViolations"), []);

    for (const user of ["manager1", "staff1_1"]) {
        await login(user);
        await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
        assert.equal(await evaluate("document.querySelector('[data-branch-select]') === null"), true);
        assert.equal(await status(api(branch)), 200);
        assert.equal(await status(api(foreign)), 403);
        assert.equal(await status(foreignPanel), 403);
    }
    await command("Network.clearBrowserCookies");
    await evaluate("document.querySelector('.schedule-booking').click()");
    await waitFor("!document.querySelector('[data-schedule-login]').hidden");
    assert.ok(await evaluate("document.querySelector('[data-schedule-scroll]').hidden"));
    assert.equal(await evaluate("document.querySelectorAll('.schedule-booking').length"), 0);
    await login("customer1");
    assert.equal(await status(api(branch)), 403);
    await navigate("/ops/schedule", "/error/403");
    assert.deepEqual(exceptions, []);
    console.log(`Trusted Chrome HTTPS: 1280, 820, 390; five roles; populated grid, keyboard, sticky scroll, XSS, session loss and refresh passed. Contrast: ${colors.map(entry => entry.contrast.toFixed(2)).join(", ")}.`);
} finally {
    if (socket?.readyState === WebSocket.OPEN) {
        socket.send(JSON.stringify({ id: 0, method: "Browser.close" }));
        socket.close();
    }
    if (child.exitCode === null && !chromeError) {
        // Chrome may need a moment to release the temporary user profile after Browser.close.
        for (let i = 0; i < 10 && child.exitCode === null; i++) await delay(120);
        if (child.exitCode === null) child.kill();
    }
    assert.equal(dirname(resolve(profile)), artifacts);
    await rm(profile, { recursive: true, force: true, maxRetries: 8, retryDelay: 120 });
}
