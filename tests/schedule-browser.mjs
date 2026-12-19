import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { dirname, join, resolve } from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { verifyCustomerPortal } from "./portal-browser.mjs";
import { openScheduleObserver } from "./schedule-live-browser.mjs";

const portalOnly = process.argv.includes("--portal");

const origin = new URL(process.env.AEROZONE_BROWSER_ORIGIN);
assert.equal(origin.protocol, "https:");
assert.equal(origin.hostname, "localhost");
const artifacts = resolve(process.env.AEROZONE_BROWSER_WORKSPACE);
const profile = await mkdtemp(join(artifacts, "chrome-"));
const chrome = process.env.AEROZONE_CHROME_PATH ?? "C:/Program Files/Google/Chrome/Application/chrome.exe";
const profileFlags = portalOnly ? ["--guest", "--disable-extensions", "--no-first-run", "--no-default-browser-check"] : [];
const child = spawn(chrome, ["--headless=new", ...profileFlags, "--remote-debugging-port=0", `--user-data-dir=${profile}`, "about:blank"],
    { windowsHide: true, stdio: "ignore" });
let chromeError;
child.on("error", error => { chromeError = error; });
let socket;
let command;
let observer;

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

async function verify() {
    const [port, browserPath] = (await until(() => readFile(join(profile, "DevToolsActivePort"), "utf8"), Boolean,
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
        if (data.method === "Page.javascriptDialogOpening" && data.params.type === "beforeunload")
            void command("Page.handleJavaScriptDialog", { accept: true });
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
            nativeVirtualKeyCode: codeValue,
            ...(key === "Enter" ? { text: "\r", unmodifiedText: "\r" } : {})
        });
        await command("Input.dispatchKeyEvent", { type: "keyUp", key, code: key, windowsVirtualKeyCode: codeValue, nativeVirtualKeyCode: codeValue });
    }
    const branch = Number(process.env.AEROZONE_BROWSER_BRANCH);
    const foreign = Number(process.env.AEROZONE_BROWSER_FOREIGN_BRANCH);
    const foreignPanel = `/ops/bookings/${Number(process.env.AEROZONE_BROWSER_FOREIGN_BOOKING)}/panel`;
    const today = process.env.AEROZONE_BROWSER_CHECKIN_DATE;
    const tomorrow = process.env.AEROZONE_BROWSER_TOMORROW;
    const createDate = process.env.AEROZONE_BROWSER_CREATE_DATE;
    const createCode = `BK${createDate.replaceAll("-", "")}-001`;
    const observedStatus = (code, value) => `[...document.querySelectorAll('.status-${value}')].some(node => node.textContent.includes(${JSON.stringify(code)}))`;
    const realtime = [];
    async function measureRealtime(operation, seen, committed) {
        const elapsed = Math.max(0, (await observer.waitFor(seen, 2500)) - committed);
        assert.ok(elapsed <= 2000, `${operation} took ${elapsed} ms after HTTP confirmed commit`);
        realtime.push(`${operation}=${elapsed}ms`);
        console.log(`AZ-020 realtime ${operation}, HTTP commit to other rendered grid: ${elapsed}ms`);
    }
    const api = (id) => `/api/schedule?branchId=${id}&date=${today}`;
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
        const expected = user.startsWith("customer") ? "/portal/search" : "/ops/schedule";
        await until(path, result => result === expected, `Login did not open ${expected}`);
    }

    await viewport(1280);
    await navigate("/ops/schedule", "/account/login");
    assert.equal(await status(api(branch)), 401);
    if (portalOnly) {
        await verifyCustomerPortal({ login, navigate, evaluate, waitFor, viewport, key, command, screenshot, branch, createDate, tomorrow });
        return;
    }
    await login("admin");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 7");
    assert.equal(await evaluate("Intl.DateTimeFormat().resolvedOptions().timeZone"), "America/Los_Angeles");
    assert.equal(await evaluate("document.querySelector('[data-schedule-date]').value"), today);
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
    })()`), "Today's grid has consecutive bookable slots for the keyboard test");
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
    assert.ok(await evaluate(`(() => {
        const slots = [...document.querySelectorAll('button.schedule-slot')];
        const slot = slots.find(current => slots.some(next =>
            next.style.gridColumnStart === current.style.gridColumnStart &&
            Number(next.style.gridRowStart) === Number(current.style.gridRowStart) + 1));
        slot?.focus();
        return Boolean(slot);
    })()`));
    await key("Enter", 13);
    await waitFor("document.querySelector('[data-schedule-panel]').open && document.querySelector('[data-counter-form]')");
    assert.ok(await evaluate("document.querySelector('[data-panel-body]').textContent.includes('Chọn khách để xem giá')"));
    await key("Escape", 27);
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.activeElement.classList.contains('schedule-slot')");
    await evaluate("document.querySelector('[data-schedule-date]').focus()");
    await key("ArrowRight", 39);
    assert.equal(await evaluate("document.querySelector('[data-schedule-date]').value"), today);

    await evaluate("window.originalSchedule = true; document.querySelectorAll('[data-date-step]')[1].click()");
    await waitFor(`document.querySelector('[data-schedule-date]').value === ${JSON.stringify(tomorrow)} && !document.querySelector('[data-schedule-scroll]').hidden`);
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

    await viewport(1280);
    const field = (selector, value) => evaluate(`(() => {
        const field = document.querySelector(${JSON.stringify(selector)});
        field.value = ${JSON.stringify(value)};
        field.dispatchEvent(new Event(field.tagName === 'SELECT' || field.type === 'date' ? 'change' : 'input', { bubbles: true }));
    })()`);
    const openSlot = async row => {
        await evaluate(`[...document.querySelectorAll('button.schedule-slot')].find(button =>
            button.style.gridColumnStart === '2' && button.style.gridRowStart === '${row}').click()`);
        await waitFor("document.querySelector('[data-counter-form]')");
    };
    const quoteReady = () => waitFor("document.querySelector('[data-booking-quote] details')");
    const chooseAn = async () => {
        await field("[data-booking-search]", "0900000001");
        try {
            await waitFor("document.querySelector('[data-booking-suggestions] button')");
        } catch (error) {
            const diagnostics = await evaluate(`(async () => {
                const response = await fetch('/api/customers/search?q=0900000001');
                return { http: response.status, body: await response.text(),
                    suggestions: document.querySelector('[data-booking-suggestions]')?.textContent,
                    status: document.querySelector('[data-booking-status]')?.textContent,
                    search: document.querySelector('[data-booking-search]')?.value };
            })()`);
            throw new Error(`${error.message}: ${JSON.stringify(diagnostics)} · ${JSON.stringify(exceptions)}`);
        }
        await evaluate("document.querySelector('[data-booking-suggestions] button').click()");
    };
    const inlineGap = "document.querySelector('[data-booking-error=end]').textContent.includes('30 phút')";
    await field("[data-schedule-date]", createDate);
    await waitFor("document.querySelectorAll('.schedule-booking').length === 2 && !document.querySelector('[data-schedule-scroll]').hidden");
    await openSlot(9);
    assert.equal(await evaluate("document.querySelector('[name=start]').value"), "09:30");
    await chooseAn();
    await waitFor(inlineGap);
    await screenshot("counter-gap.png");
    await evaluate("document.querySelector('[data-booking-reselect]').click()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.querySelectorAll('.schedule-booking').length === 2");
    await openSlot(8);
    await quoteReady();
    assert.equal(await evaluate("document.querySelector('[data-counter-form] [name=end]').value"), "10:00");
    await evaluate("document.querySelector('[data-booking-reselect]').click()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.querySelectorAll('.schedule-booking').length === 2");
    await openSlot(23);
    assert.equal(await evaluate("document.querySelector('[name=start]').value"), "16:30");
    assert.equal(await evaluate("document.activeElement.name"), "end");
    await quoteReady();
    await command("Page.bringToFront");
    const advanceEnd = () => evaluate(`(() => {
        const button = document.querySelector('[data-end-step="1"]');
        button.focus();
        if (document.activeElement !== button || button.matches(':disabled')) throw new Error('End time control is not keyboard focusable');
        button.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', bubbles: true, cancelable: true }));
    })()`);
    await advanceEnd();
    await waitFor("document.querySelector('[data-counter-form] [name=end]').value === '18:00'");
    await quoteReady();
    const quoteSamples = [];
    for (const [step, end] of [[1, "18:30"], [-1, "18:00"], [1, "18:30"], [-1, "18:00"], [1, "18:30"]]) {
        quoteSamples.push(await evaluate(`new Promise((resolve, reject) => {
            const button = document.querySelector('[data-end-step="${step}"]');
            const quote = document.querySelector('[data-booking-quote]');
            const start = performance.now();
            const observer = new MutationObserver(() => {
                if (!quote.querySelector('li:last-child')?.textContent.includes('${end}')) return;
                observer.disconnect();
                clearTimeout(timeout);
                resolve(performance.now() - start);
            });
            const timeout = setTimeout(() => { observer.disconnect(); reject(new Error('Quote did not update')); }, 4000);
            observer.observe(quote, { childList: true, subtree: true });
            button.focus();
            button.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', bubbles: true, cancelable: true }));
        })`));
    }
    assert.equal(await evaluate("document.querySelectorAll('[data-booking-quote] li').length"), 4);
    assert.ok(await evaluate(`['220.000','198.000','60.000'].every(value => document.querySelector('[data-booking-quote]').textContent.includes(value))`));
    quoteSamples.sort((a, b) => a - b);
    console.log(`Real Kestrel HTTPS end-time to rendered quote (250 ms debounce included); samples=${quoteSamples.length}; minMs=${quoteSamples[0].toFixed(2)}; medianMs=${quoteSamples[2].toFixed(2)}; maxMs=${quoteSamples[4].toFixed(2)}`);
    for (const width of [1280, 820, 390]) {
        await viewport(width);
        assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth && document.querySelector('.counter-booking').scrollWidth <= document.querySelector('.counter-booking').clientWidth + 1"));
        await screenshot(`counter-${width}.png`);
    }
    await field("[data-booking-search]", "0900000002");
    await evaluate("document.querySelector('[data-booking-exact]').click()");
    await waitFor("document.querySelector('[data-booking-customer]').textContent.includes('…')");
    assert.equal(await evaluate("document.querySelector('[data-counter-form] [name=name]').value"), "");
    await field("[data-quick-name]", "Khách trình duyệt fixture");
    await field("[data-quick-phone]", "0911222334");
    await evaluate("document.querySelector('[data-booking-quick]').open = true; document.querySelector('[data-quick-save]').click()");
    await waitFor("document.querySelector('[data-booking-customer]').textContent === 'Khách trình duyệt fixture'");
    await evaluate("document.querySelector('[data-booking-quick]').open = true; document.querySelector('[data-quick-save]').click()");
    await waitFor("document.querySelector('[data-quick-message]').textContent.includes('đã có hồ sơ')");
    await waitFor("document.querySelector('[data-booking-suggestions] button')");
    await evaluate(`(() => {
        const original = window.fetch;
        window.fetch = async (url, options) => {
            const result = await original(url, options);
            if (url === '/api/customers/quick-add') {
                await new Promise(resolve => { window.releaseQuickAdd = resolve; });
                window.fetch = original;
            }
            return result;
        };
    })()`);
    await field("[data-quick-name]", "Fixture phản hồi đến muộn");
    await field("[data-quick-phone]", "0911222335");
    await evaluate("document.querySelector('[data-quick-save]').click()");
    await waitFor("typeof window.releaseQuickAdd === 'function'");
    await chooseAn();
    await evaluate("window.releaseQuickAdd()");
    await waitFor("document.querySelector('[data-quick-message]').textContent.includes('Đã tạo hồ sơ khách')");
    assert.equal(await evaluate("document.querySelector('[data-booking-customer]').textContent"), "Nguyễn Văn An");
    await quoteReady();
    await field("[data-counter-form] [name=name]", "Liên hệ riêng của booking");
    await field("[data-counter-form] [name=phone]", "");
    await field("[data-counter-form] [name=notes]", "Chỉ fixture Chrome");
    observer = await openScheduleObserver(`ws://127.0.0.1:${port}${browserPath}`, origin, process.env.AEROZONE_BROWSER_FIXTURE_PASSWORD);
    await observer.date(createDate);
    await evaluate(`(() => {
        const real = window.fetch;
        window.bookingKeys = [];
        window.fetch = async (url, options) => {
            const response = await real(url, options);
            if (url !== '/ops/bookings' || options?.method !== 'POST') return response;
            bookingKeys.push(options.body.get('requestKey'));
            if (bookingKeys.length === 1) {
                window.createdCommitAt = Date.now();
                throw new TypeError('Simulated loss of a committed response');
            }
            if (bookingKeys.length === 2) return Response.json({ id: 1, code: "Incomplete confirmation" });
            return response;
        };
        const submit = document.querySelector('[data-counter-form] button[type=submit]');
        submit.click();
        submit.click();
    })()`);
    await waitFor("!document.querySelector('[data-booking-recover]').hidden && !document.querySelector('[data-booking-recover]').disabled");
    await measureRealtime('create', observedStatus(createCode, 'Pending'), await evaluate('createdCommitAt'));
    assert.equal(await evaluate("window.bookingKeys.length"), 1);
    assert.ok(await evaluate("document.querySelector('[data-booking-inputs]').disabled"));
    assert.equal(await evaluate("window.dispatchEvent(new Event('beforeunload', { cancelable: true }))"), false);
    await evaluate("document.querySelector('[data-schedule-panel]').requestClose()");
    assert.ok(await evaluate("document.querySelector('[data-schedule-panel]').open"));
    await evaluate("document.querySelector('[data-booking-recover]').click()");
    await waitFor("window.bookingKeys.length === 2 && !document.querySelector('[data-booking-recover]').disabled");
    assert.ok(await evaluate("document.querySelector('[data-booking-inputs]').disabled"));
    await evaluate("document.querySelector('[data-booking-recover]').click()");
    await waitFor("document.querySelector('[data-panel-body] dl')?.textContent.includes('Liên hệ riêng của booking')");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 3");
    assert.ok(await evaluate("window.bookingKeys.length === 3 && new Set(bookingKeys).size === 1"));
    assert.equal(await evaluate("window.dispatchEvent(new Event('beforeunload', { cancelable: true }))"), true);
    assert.ok(await evaluate(`document.querySelector('[data-booking-notice]').textContent.includes(${JSON.stringify(createCode.slice(0, -3))})`));
    await screenshot("counter-saved.png");
    await evaluate("document.querySelector('[data-schedule-panel]').requestClose()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open");
    await openSlot(14);
    await chooseAn();
    await quoteReady();
    await field("[data-counter-form] [name=notes]", "Giữ ghi chú khi trùng giờ");
    const rivalStatus = await evaluate(`(() => {
        const form = document.querySelector('[data-counter-form]');
        const data = new URLSearchParams(new FormData(form));
        data.set('customerId', ${JSON.stringify(process.env.AEROZONE_BROWSER_CUSTOMER)});
        data.set('requestKey', crypto.randomUUID().replaceAll('-', ''));
        return fetch('/ops/bookings', { method: 'POST', body: data }).then(response => response.status);
    })()`);
    assert.equal(rivalStatus, 201);
    await evaluate("document.querySelector('[data-counter-form] button[type=submit]').click()");
    await waitFor("document.querySelector('[data-booking-error=end]').textContent.includes('đã có người đặt')");
    await waitFor("document.querySelectorAll('.schedule-booking').length === 4");
    assert.equal(await evaluate("document.querySelector('[data-counter-form] [name=notes]').value"), "Giữ ghi chú khi trùng giờ");
    await evaluate("document.querySelector('[data-booking-reselect]').click()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open && document.querySelectorAll('.schedule-booking').length === 4");

    const lifecycleClick = async label => {
        const selector = `[...document.querySelectorAll('.booking-lifecycle button')].find(b => b.textContent === ${JSON.stringify(label)} && !b.disabled)`;
        await waitFor(`Boolean(${selector})`);
        await evaluate(`${selector}.click()`);
    };
    const lifecycleBooking = async code => {
        const selector = `[...document.querySelectorAll('.schedule-booking')].find(b => b.textContent.includes(${JSON.stringify(code)}))`;
        await waitFor(`Boolean(${selector})`);
        await evaluate(`${selector}.click()`);
        await waitFor("document.querySelector('.booking-lifecycle')");
    };
    await lifecycleBooking(createCode);
    await lifecycleClick("Thu cọc");
    const amountField = ".booking-lifecycle-fields input[inputmode=numeric]";
    await field(amountField, "20000");
    await field(".booking-lifecycle-fields select", "BankTransfer");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Điền chứng từ')");
    await field(".booking-lifecycle-fields fieldset:nth-of-type(1) label:nth-child(1) input", "123456");
    await field(".booking-lifecycle-fields fieldset:nth-of-type(1) label:nth-child(2) input", "0000123456");
    await field(".booking-lifecycle-fields fieldset:nth-of-type(2) input:not([type=checkbox])", "BROWSER-EVIDENCE-1");
    await evaluate("document.querySelector('.booking-lifecycle-fields [type=checkbox]').click()");
    await lifecycleClick("Kiểm tra trước khi ghi");
    assert.ok(await evaluate("document.querySelector('.booking-lifecycle').textContent.includes('••••3456')"));
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('tài khoản nhận thuộc chi nhánh')");
    await field(".booking-lifecycle-fields select", "Cash");
    await lifecycleClick("Kiểm tra trước khi ghi");
    assert.equal(await evaluate("document.querySelector('.booking-lifecycle [role=status]').textContent"), "");
    await screenshot("lifecycle-confirm-cash.png");
    await evaluate(`(() => {
        const real = window.fetch;
        window.depositSubmissions = [];
        window.fetch = async (url, options) => {
            if (!/\\/payments$/.test(url) || options?.method !== 'POST') return real(url, options);
            window.originalDepositVersion ??= options.body.get('rowVersion');
            if (window.forceStaleDeposit) {
                window.forceStaleDeposit = false;
                const body = new URLSearchParams(options.body);
                body.set('rowVersion', originalDepositVersion);
                return real(url, { ...options, body });
            }
            depositSubmissions.push(options.body.get('idempotencyKey'));
            const response = await real(url, options);
            if (depositSubmissions.length === 1 || depositSubmissions.length === 4) {
                if (response.status !== 201) throw new Error('Expected persisted deposit before simulated response loss');
                if (depositSubmissions.length === 4) window.depositCommitAt = Date.now();
                throw new TypeError('Simulated loss after payment commit');
            }
            if (depositSubmissions.length === 2) return Response.json({ bookingId: 1, status: 'Pending' });
            return response;
        };
    })()`);
    await evaluate(`(() => {
        const confirm = [...document.querySelectorAll('.booking-lifecycle button')].find(b => b.textContent === 'Xác nhận');
        confirm.click();
        confirm.click();
    })()`);
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Chưa xác định kết quả')");
    assert.equal(await evaluate("window.dispatchEvent(new Event('beforeunload', {cancelable:true}))"), false);
    await evaluate("document.querySelector('[data-schedule-panel]').requestClose()");
    assert.ok(await evaluate("document.querySelector('[data-schedule-panel]').open"));
    await lifecycleClick("Kiểm tra lại cùng yêu cầu");
    await waitFor("depositSubmissions.length === 2 && [...document.querySelectorAll('.booking-lifecycle button')].some(b => b.textContent === 'Kiểm tra lại cùng yêu cầu')");
    await lifecycleClick("Kiểm tra lại cùng yêu cầu");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('40.000')");
    assert.ok(await evaluate("depositSubmissions.length === 3 && new Set(depositSubmissions).size === 1"));
    await screenshot("lifecycle-partial.png");

    await lifecycleClick("Thu cọc");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await evaluate("window.forceStaleDeposit = true");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('Đơn đã thay đổi')");
    await lifecycleClick("Thu cọc");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Chưa xác định kết quả')");
    assert.ok(await evaluate(`(() => {
        const value = JSON.parse(sessionStorage.getItem('aerozone.deposit.receipt.v1'));
        return Object.keys(value).sort().join(',') === 'id,key' && /^[a-f0-9]{32}$/.test(value.key);
    })()`));
    await measureRealtime('deposit', observedStatus(createCode, 'Confirmed'), await evaluate('depositCommitAt'));
    await navigate("/ops/schedule");
    await field("[data-schedule-date]", createDate);
    await lifecycleBooking(createCode);
    await evaluate(`(() => {
        const real = window.fetch;
        let receiptLookups = 0;
        window.fetch = (url, options) => {
            if (String(url).endsWith('/payments/receipt')) {
                receiptLookups++;
                if (receiptLookups === 1) return Promise.resolve(Response.json({ outcome: 'missing' }));
                if (receiptLookups === 2) return Promise.reject(new TypeError('Simulated receipt lookup failure'));
            }
            return real(url, options);
        };
    })()`);
    await lifecycleClick("Kiểm tra biên nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Yêu cầu trước vẫn có thể đang xử lý')");
    assert.ok(await evaluate("[...document.querySelectorAll('.booking-lifecycle button')].some(b => b.textContent.startsWith('Đã đối chiếu'))"));
    await lifecycleClick("Kiểm tra biên nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Chưa xác định kết quả')");
    assert.ok(await evaluate("sessionStorage.getItem('aerozone.deposit.receipt.v1') && [...document.querySelectorAll('.booking-lifecycle button')].every(b => !['Thu cọc', 'Đã đối chiếu, ngừng theo dõi yêu cầu'].includes(b.textContent))"));
    await lifecycleClick("Kiểm tra biên nhận");
    await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('Đã tìm thấy phiếu')");
    assert.equal(await evaluate("sessionStorage.getItem('aerozone.deposit.receipt.v1')"), null);
    await waitFor(`[...document.querySelectorAll('.status-Confirmed')].some(b=>b.textContent.includes(${JSON.stringify(createCode)}))`);
    await screenshot("lifecycle-recovered.png");
    await evaluate("document.querySelector('[data-schedule-panel] header button').click()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open");

    await field("[data-schedule-date]", process.env.AEROZONE_BROWSER_CHECKIN_DATE);
    await observer.date(process.env.AEROZONE_BROWSER_CHECKIN_DATE);
    await lifecycleBooking(process.env.AEROZONE_BROWSER_CHECKIN_CODE);
    await lifecycleClick("Check-in");
    await evaluate(`(() => { const real = window.fetch; window.fetch = async (...args) => {
        const response = await real(...args); if (String(args[0]).endsWith('/check-in') && response.ok) window.checkInCommitAt = Date.now();
        return response; }; })()`);
    await key("Tab", 9);
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Đã check-in lúc')");
    await waitFor(`[...document.querySelectorAll('.status-CheckedIn')].some(b=>b.textContent.includes(${JSON.stringify(process.env.AEROZONE_BROWSER_CHECKIN_CODE)}))`);
    await measureRealtime('check-in', observedStatus(process.env.AEROZONE_BROWSER_CHECKIN_CODE, 'CheckedIn'), await evaluate('checkInCommitAt'));
    await viewport(390);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("lifecycle-checkin-mobile.png");
    await viewport(820);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("lifecycle-checkin-tablet.png");
    await evaluate("document.querySelector('[data-schedule-panel] header button').click()");
    await waitFor("!document.querySelector('[data-schedule-panel]').open");

    const settlementDate = process.env.AEROZONE_BROWSER_SETTLEMENT_DATE;
    const ordinary = process.env.AEROZONE_BROWSER_SETTLEMENT_CODE;
    const zero = process.env.AEROZONE_BROWSER_ZERO_CODE;
    await field("[data-schedule-date]", settlementDate);
    await lifecycleBooking(ordinary);
    await lifecycleClick("Ghi nhận quyết toán");
    await field(amountField, "100000");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Dự kiến đơn vẫn Đã check-in')");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('Đơn vẫn Đã check-in')");
    await viewport(1280);
    await screenshot("final-partial-desktop.png");
    await lifecycleClick("Ghi nhận quyết toán");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await evaluate(`(() => {
        const original = window.fetch;
        window.fetch = async (url, options) => {
            const response = await original(url, options);
            if (!String(url).endsWith('/complete') || !response.ok || window.releaseFinalResponse) return response;
            const json = response.json.bind(response);
            response.json = async () => {
                const data = await json();
                setTimeout(() => { window.lateFinalDelivered = true; }, 0);
                return data;
            };
            await new Promise(resolve => { window.releaseFinalResponse = resolve; });
            return response;
        };
    })()`);
    await evaluate(`(() => { const confirm = [...document.querySelectorAll('.booking-lifecycle button')].find(x => x.textContent === 'Xác nhận'); confirm.click(); confirm.click(); })()`);
    await waitFor("typeof window.releaseFinalResponse === 'function'");
    await evaluate(`(() => {
        window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
        window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
    })()`);
    await lifecycleBooking(ordinary);
    await lifecycleClick("Kiểm tra biên nhận");
    await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('+25') && document.querySelector('[data-booking-notice]').textContent.includes('505')");
    await waitFor(`[...document.querySelectorAll('.status-Completed')].some(b=>b.textContent.includes(${JSON.stringify(ordinary)}))`);
    await viewport(820);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("final-award-tablet.png");
    await evaluate("document.querySelector('[data-schedule-panel] header button').click()");
    await lifecycleBooking(zero);
    await evaluate(`(() => {
        const original = window.fetch;
        window.fetch = async (url, options) => {
            const response = await original(url, options);
            if (String(url).endsWith('/complete') && response.ok) throw new TypeError('Fixture lost committed zero-payment response');
            return response;
        };
    })()`);
    await lifecycleClick("Hoàn tất đơn");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('.booking-lifecycle').textContent.includes('Chưa xác định kết quả')");
    assert.ok(await evaluate(`(() => { const x = JSON.parse(sessionStorage.getItem('aerozone.deposit.receipt.v1')); return x.mode === 'complete' && Object.keys(x).length === 3; })()`));
    const pendingZero = await evaluate("sessionStorage.getItem('aerozone.deposit.receipt.v1')");
    await evaluate("window.releaseFinalResponse()");
    await waitFor("window.lateFinalDelivered === true");
    assert.equal(await evaluate("sessionStorage.getItem('aerozone.deposit.receipt.v1')"), pendingZero);
    assert.ok(await evaluate("document.querySelector('.booking-lifecycle').textContent.includes('Chưa xác định kết quả')"));
    await navigate("/ops/schedule");
    await field("[data-schedule-date]", settlementDate);
    await lifecycleBooking(zero);
    await lifecycleClick("Kiểm tra biên nhận");
    await waitFor("sessionStorage.getItem('aerozone.deposit.receipt.v1') === null && document.querySelector('[data-booking-notice]').textContent.includes('Đã hoàn tất đơn')");
    await waitFor("document.querySelector('.booking-lifecycle')?.textContent.includes('Hoàn tất lúc')");
    await viewport(390);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("final-zero-recovery-mobile.png");
    await evaluate("document.querySelector('[data-schedule-panel] header button').click()");
    const correction = process.env.AEROZONE_BROWSER_CORRECTION_CODE;
    await login("staff1_1");
    await lifecycleBooking(correction);
    assert.equal(await evaluate("[...document.querySelectorAll('.booking-lifecycle button')].some(x => x.textContent === 'Ghi điều chỉnh đã xác minh')"), false);
    await login("manager1");
    await lifecycleBooking(correction);
    await lifecycleClick("Ghi điều chỉnh đã xác minh");
    await field(".booking-lifecycle-fields textarea", "Chứng từ bổ sung đã đối chiếu trong bộ kiểm thử");
    await field(".booking-lifecycle-fields fieldset:nth-of-type(2) input:not([type=checkbox])", "BROWSER-CASH-CORRECTION");
    await evaluate("document.querySelector('.booking-lifecycle-fields [type=checkbox]').click()");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('Đã ghi điều chỉnh') && document.querySelector('[data-booking-notice]').textContent.includes('+1')");
    await waitFor("document.querySelector('.booking-lifecycle')?.textContent.includes('Hoàn tất lúc')");
    await screenshot("completed-correction-mobile.png");
    await evaluate("document.querySelector('[data-schedule-panel] header button').click()");
    await waitFor("document.querySelector('.schedule-booking') && !document.querySelector('[data-schedule-scroll]').hidden");
    await command("Network.clearBrowserCookies");
    await evaluate("document.querySelector('.schedule-booking').click()");
    await waitFor("!document.querySelector('[data-schedule-login]').hidden");
    assert.ok(await evaluate("document.querySelector('[data-schedule-scroll]').hidden"));
    assert.equal(await evaluate("document.querySelectorAll('.schedule-booking').length"), 0);
    await login("customer1");
    assert.equal(await status(api(branch)), 403);
    await navigate("/ops/schedule", "/error/403");
    const early = process.env.AEROZONE_BROWSER_CANCEL_EARLY_ID;
    const late = process.env.AEROZONE_BROWSER_CANCEL_LATE_ID;
    const earlyCode = process.env.AEROZONE_BROWSER_CANCEL_EARLY_CODE;
    const earlyDay = process.env.AEROZONE_BROWSER_CANCEL_EARLY_DATE;
    await login("staff1_1");
    await field("[data-schedule-date]", earlyDay);
    await observer.date(earlyDay);
    await observer.waitFor(observedStatus(earlyCode, 'Confirmed'));
    await lifecycleBooking(earlyCode);
    await evaluate("[...document.querySelectorAll('[data-panel-body] button')].find(b => b.textContent === 'Hủy đơn').click()");
    await waitFor("document.querySelector('[data-panel-body] form[data-financial-form]')");
    assert.equal(await evaluate("document.querySelector('[data-panel-body] [name=newRefund]').value"), "198000");
    assert.ok(await evaluate("window.invalid === undefined"));
    await field("[data-panel-body] [name=reason]", "Xác nhận hủy sớm");
    await viewport(1280);
    await screenshot("cancellation-preview-desktop.png");
    await evaluate(`(() => { const real = window.fetch; window.fetch = async (...args) => {
        const response = await real(...args); if (String(args[0]).endsWith('/cancel') && args[1]?.method === 'POST' && response.ok)
            window.cancelCommitAt = Date.now(); return response; }; })()`);
    await evaluate("document.querySelector('[data-panel-body] [type=submit]').click()");
    await waitFor("document.querySelector('[data-booking-notice] a')");
    await measureRealtime('cancel', `!(${observedStatus(earlyCode, 'Confirmed')})`, await evaluate('cancelCommitAt'));
    const earlyRefund = await evaluate("document.querySelector('[data-booking-notice] a').getAttribute('href')");
    await waitFor(`!document.querySelector('[data-schedule-scroll]').hidden && ![...document.querySelectorAll('.schedule-booking')].some(b => b.textContent.includes(${JSON.stringify(earlyCode)}))`);
    await navigate(`/ops/bookings/${late}/cancel`);
    await waitFor("document.querySelector('form[data-financial-form]')");
    assert.equal(await evaluate("document.querySelector('[name=retention]').value"), "60000");
    assert.equal(await evaluate("document.querySelector('[name=newRefund]').value"), "138000");
    await field("textarea[name=reason]", "Xác nhận hủy muộn");
    await evaluate("document.querySelector('form[data-financial-form] button[type=submit]').click()");
    await waitFor("document.querySelector('[data-financial-status]').textContent.includes('Đã hủy đơn')");
    await navigate(earlyRefund);
    await waitFor("document.querySelector('main').textContent.includes('Chờ duyệt')");
    const approve = JSON.stringify("form[action$='/approve']");
    const settle = JSON.stringify("form[action$='/settle']");
    assert.equal(await evaluate(`Boolean(document.querySelector(${approve}))`), false);
    await login("manager1");
    await navigate(earlyRefund);
    await waitFor(`document.querySelector(${approve})`);
    await evaluate(`document.querySelector(${approve}).querySelector('button[type=submit]').click()`);
    await waitFor(`document.querySelector(${settle})?.querySelector('[name=confirmedPaid]')`);
    await viewport(820);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("refund-approved-tablet.png");
    await field("[name=reference]", "LOCAL-BROWSER-REFUND");
    await field("form[action$='/settle'] [name=reason]", "Đã kiểm tra biên nhận mô phỏng");
    await evaluate("document.querySelector('[name=confirmedPaid]').click()");
    await evaluate(`(() => {
        const original = window.fetch;
        window.fetch = async (url, options) => {
            const response = await original(url, options);
            if (String(url).endsWith('/settle') && response.ok) throw new TypeError('Lost committed payout response');
            return response;
        };
    })()`);
    await evaluate(`document.querySelector(${settle}).querySelector('button[type=submit]').click()`);
    await waitFor(`document.querySelector(${settle}).querySelector('[data-financial-status]').textContent.includes('Chưa xác định')`);
    assert.ok(await evaluate(`(() => {
        const entry = Object.keys(sessionStorage).find(k => k.startsWith('aerozone:finance:refund-'));
        return Object.keys(JSON.parse(sessionStorage.getItem(entry))).sort().join(',') === 'action,key';
    })()`));
    await command("Page.reload", { ignoreCache: true });
    await waitFor("document.querySelector('form[data-recovery-only] button:not([hidden])')");
    await evaluate("document.querySelector('form[data-recovery-only] button').click()");
    await waitFor("document.querySelector('main').textContent.includes('Đã hoàn') && !Object.keys(sessionStorage).some(k => k.startsWith('aerozone:finance:refund-'))");
    await viewport(390);
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("refund-recovered-mobile.png");
    for (const [format, width, name, copy] of [["A5", 1280, "invoice-a5", "Bản phát hành"], ["Thermal80", 390, "invoice-80mm", "BẢN IN LẠI"]]) {
        const invoice = `/ops/invoices/${early}`;
        await viewport(width);
        await navigate(`${invoice}?format=${format}`, invoice);
        await waitFor("document.querySelector('[data-invoice-copy]')?.textContent === 'Xem trước'");
        assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth && window.invalid === undefined"));
        await evaluate("document.querySelector('form[data-financial-form] button[type=submit]').click()");
        await waitFor(`document.querySelector('[data-invoice-copy]').textContent === ${JSON.stringify(copy)}`);
        await command("Emulation.setEmulatedMedia", { media: "print" });
        assert.equal(await evaluate("getComputedStyle(document.querySelector('.invoice-controls')).display"), "none");
        const pdf = await command("Page.printToPDF", { printBackground: false, preferCSSPageSize: true });
        await writeFile(join(artifacts, `${name}.pdf`), Buffer.from(pdf.data, "base64"));
        await command("Emulation.setEmulatedMedia", { media: "" });
        await screenshot(`${name}.png`);
    }
    await login("staff1_1");
    await viewport(390);
    const walkForm = '[data-recurring-form="walk"]';
    try {
        await waitFor(`document.querySelector(${JSON.stringify(walkForm)})?.dataset.recurringReady === "true"`);
        await evaluate("document.querySelector('[data-walk-in-open]').click()");
        await waitFor(`document.querySelector(${JSON.stringify(walkForm)}).elements.confirmedStart.value`);
    } catch (error) {
        const status = await evaluate("document.querySelector('[data-walk-in-dialog] [data-recurring-status]')?.textContent");
        throw new Error(`WalkIn chưa sẵn sàng: ${error.message} · ${status} · ${JSON.stringify(exceptions)}`);
    }
    const walkCourt = await evaluate(`[...document.querySelector(${JSON.stringify(walkForm)}).elements.courtId.options].find(o => o.value && !o.disabled)?.value`);
    assert.ok(walkCourt, "WalkIn fixture needs one eligible court");
    await field(`${walkForm} [name=courtId]`, walkCourt);
    await evaluate(`document.querySelector(${JSON.stringify(walkForm + " [data-recurring-preview]")}).click()`);
    await waitFor(`!document.querySelector(${JSON.stringify(walkForm + " [type=submit]")}).disabled`);
    assert.ok(await evaluate("(() => { const d = document.querySelector('[data-walk-in-dialog]'); return d.scrollWidth <= d.clientWidth + 1; })()"));
    await screenshot("walk-in-mobile.png");
    await evaluate(`document.querySelector(${JSON.stringify(walkForm + " [type=submit]")}).click()`);
    try {
        await waitFor("document.querySelector('[data-booking-notice]').textContent.includes('Đã nhận sân')");
    } catch (error) {
        const status = await evaluate("document.querySelector('[data-walk-in-dialog] [data-recurring-status]').textContent");
        throw new Error(`${error.message} · ${status} · ${JSON.stringify(exceptions)}`);
    }
    await waitFor("document.querySelector('[data-panel-body]')?.textContent.includes('Khách lẻ')");
    await lifecycleClick("Ghi nhận quyết toán");
    await lifecycleClick("Kiểm tra trước khi ghi");
    await lifecycleClick("Xác nhận");
    await waitFor("document.querySelector('.booking-lifecycle')?.textContent.includes('Hoàn tất lúc')");

    await viewport(1280);
    await navigate("/ops/fixed-schedules");
    const fixedForm = '[data-recurring-form="fixed"]';
    async function previewFixed() {
        await waitFor(`document.querySelector(${JSON.stringify(fixedForm)})?.dataset.recurringReady === "true"`);
        await field(`${fixedForm} [name=courtId]`, process.env.AEROZONE_BROWSER_FIXED_COURT);
        await field(`${fixedForm} [name=weekday]`, "3");
        await field(`${fixedForm} [name=startDate]`, process.env.AEROZONE_BROWSER_FIXED_DATE);
        await field(`${fixedForm} [name=startTime]`, "18:00");
        await field(`${fixedForm} [name=endTime]`, "19:00");
        await field("[data-customer-query]", "0900000001");
        await evaluate("document.querySelector('[data-customer-find]').click()");
        await waitFor("document.querySelector('[data-customer-choices] button')");
        await evaluate("document.querySelector('[data-customer-choices] button').click()");
        await evaluate("document.querySelector('[data-recurring-preview]').click()");
    }
    await previewFixed();
    await waitFor("document.querySelectorAll('[data-recurring-results] li').length === 4");
    assert.equal(await evaluate("[...document.querySelectorAll('[data-recurring-results] li')].filter(x => x.textContent.includes('đã có người đặt')).length"), 1);
    await evaluate(`(() => {
        const original = window.fetch;
        let lost = false;
        window.fetch = async (url, options) => {
            const fixedCreate = new URL(url, location.href).pathname === '/ops/fixed-schedules' && options.method === 'POST';
            if (fixedCreate && lost) return new Response(
                JSON.stringify({ code: 'BKG_CONCURRENCY', detail: 'Lịch đang được xử lý.' }),
                { status: 409, headers: { 'Content-Type': 'application/problem+json' } });
            const response = await original(url, options);
            if (fixedCreate && response.ok) {
                lost = true;
                throw new TypeError('Lost fixed schedule acknowledgement');
            }
            return response;
        };
    })()`);
    await evaluate("document.querySelector('[data-recurring-form] [type=submit]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('Chưa xác định')");
    const fixedReceiptKey = "aerozone:recurring:/ops/fixed-schedules/receipt";
    const pendingFixedKey = await evaluate(`sessionStorage.getItem(${JSON.stringify(fixedReceiptKey)})`);
    assert.match(pendingFixedKey, /^[a-z0-9]{32}$/);
    await evaluate("document.querySelector('[data-recurring-form] [type=submit]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('đang được xử lý')");
    assert.equal(await evaluate(`sessionStorage.getItem(${JSON.stringify(fixedReceiptKey)})`), pendingFixedKey);
    await command("Page.reload", { ignoreCache: true });
    await waitFor("document.querySelector('[data-recurring-recover]:not([hidden])')");
    await evaluate("document.querySelector('[data-recurring-recover]').click()");
    await waitFor("document.querySelector('[data-recurring-results] a')");
    const fixedDetail = await evaluate("document.querySelector('[data-recurring-results] a').getAttribute('href')");
    await previewFixed();
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('Cả bốn tuần')");
    assert.equal(await evaluate("document.querySelector('[data-recurring-form] [type=submit]').disabled"), true);
    await viewport(820);
    await navigate(fixedDetail);
    await field("[name=reason]", "Khách thay đổi lịch");
    await evaluate("document.querySelector('[data-recurring-preview]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('3 đơn đủ điều kiện')");
    await evaluate("document.querySelector('[data-recurring-form] [type=submit]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('Đã hủy 3 đơn')");
    assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth"));
    await screenshot("fixed-cancel-tablet.png");

    const staleFixed = process.env.AEROZONE_BROWSER_STALE_FIXED_ID;
    const fixedChildCancel = `/ops/bookings/${process.env.AEROZONE_BROWSER_STALE_FIXED_CHILD_ID}/cancel`;
    await navigate(`/ops/fixed-schedules/${staleFixed}`);
    await field("[name=reason]", "Ngừng lịch sau khi kiểm tra lại");
    await evaluate("document.querySelector('[data-recurring-preview]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('1 đơn đủ điều kiện')");
    const individual = await evaluate(`(async () => {
        const url = ${JSON.stringify(fixedChildCancel)};
        const html = await (await fetch(url)).text();
        const page = new DOMParser().parseFromString(html, 'text/html');
        const body = new URLSearchParams(new FormData(page.querySelector('form[data-financial-form]')));
        body.set('reason', 'Hủy riêng trước khi ngừng lịch');
        body.set('idempotencyKey', crypto.randomUUID().replaceAll('-', ''));
        const response = await fetch(url, { method: 'POST', headers: { Accept: 'application/json' }, body });
        return { status: response.status, data: await response.json() };
    })()`);
    assert.equal(individual.status, 200);
    await evaluate("document.querySelector('[data-recurring-form] [type=submit]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('đã thay đổi')");
    assert.equal(await evaluate("document.querySelector('[data-recurring-form] [type=submit]').disabled"), true);
    await evaluate("document.querySelector('[data-recurring-preview]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('0 đơn đủ điều kiện')");
    await evaluate("document.querySelector('[data-recurring-form] [type=submit]').click()");
    await waitFor("document.querySelector('[data-recurring-status]').textContent.includes('Đã hủy 0 đơn')");
    await evaluate("document.querySelector('a[href=\"/ops/refunds\"]').click()");
    await waitFor("location.pathname === '/ops/refunds' && document.querySelector('main').textContent.includes('Chờ duyệt')");
    const fallback = await observer.verifyFallback();
    console.log(`AZ-020 fallback over real disconnected transport; firstPoll=${fallback.pollMs}ms; reconnectAndRefresh=${fallback.reconnectMs}ms`);
    assert.equal(await status('/manage/audit-logs'), 403);
    await login('admin');
    await navigate('/manage/audit-logs?action=Booking.Created', '/manage/audit-logs');
    await waitFor("document.querySelector('main tbody a')");
    for (const width of [1280, 820, 390]) {
        await viewport(width);
        assert.ok(await evaluate('document.documentElement.scrollWidth <= innerWidth'), `Audit layout width ${width}`);
    }
    console.log(`AZ-020 realtime over trusted HTTPS, two authenticated contexts, HTTP commit response to rendered grid: ${realtime.join(', ')}`);
    assert.deepEqual(exceptions, []);
    console.log("AZ-019 Chrome: nhận sân khách lẻ, quyết toán, tạo ba tuần và bỏ một, khôi phục biên nhận, cả bốn tuần xung đột, hủy lịch cố định, xác nhận lại và ngừng lịch khi còn 0 đơn.");
    console.log(`Trusted Chrome HTTPS: 1280, 820, 390; five roles; populated grid, keyboard, sticky scroll, XSS, session loss and refresh passed. Contrast: ${colors.map(entry => entry.contrast.toFixed(2)).join(", ")}.`);
}
try {
    await verify();
} finally {
    await observer?.close();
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
