import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";

export async function verifyCustomerPortal({ login, navigate, evaluate, waitFor, viewport, key, command, screenshot, branch, createDate, tomorrow }) {
    async function fieldPortal(selector, value) {
        await evaluate(`(() => {const field = document.querySelector(${JSON.stringify(selector)});
            field.value = ${JSON.stringify(value)}; field.dispatchEvent(new Event("change"));})()`);
    }
    await login("customer1");

    await navigate("/portal/search");
    await fieldPortal("#branch", String(branch));
    await waitFor("document.querySelector('#courts button:disabled')");
    assert.ok(await evaluate("Array.from(document.querySelectorAll('#courts button')).some(b => b.textContent.includes('Quá hạn'))"));
    await fieldPortal("#date", createDate);
    const court = Number(process.env.AEROZONE_BROWSER_FIXED_COURT);
    const portalSlot = index => `button[data-court='${court}'][data-index='${index}']`;
    const slotNode = index => `document.querySelector(${JSON.stringify(portalSlot(index))})`;
    await waitFor(`${slotNode(4)}?.textContent.includes('Đã đặt')`);
    assert.ok(await evaluate(`${slotNode(4)}.disabled`));
    assert.ok(await evaluate(`(async () => {
        const response = await fetch('/api/availability?' + new URLSearchParams({
            branchId:document.querySelector('#branch').value, date:document.querySelector('#date').value
        }));
        const data = await response.json();
        return response.headers.get('cache-control')?.includes('no-store') &&
            Object.keys(data).join() === 'courts' && data.courts.length > 0 &&
            data.courts.every(court => Object.keys(court).sort().join() === 'id,name,slots,type' &&
                court.slots.length === 36 && court.slots.every(slot => ['occupied','free','late'].includes(slot)));
    })()`), "Customer network response contains only public court information and slot states");
    for (const width of [1280, 820, 390, 360]) {
        await viewport(width);
        assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth && document.querySelector('#next').getBoundingClientRect().width > 0"));
    }

    await evaluate(`${slotNode(7)}.click();${slotNode(8)}.click()`);
    await waitFor("document.querySelector('#status').textContent.includes('30')");
    await fieldPortal("#date", tomorrow);
    await waitFor(`${slotNode(21)} && !${slotNode(21)}.disabled`);
    const point = await evaluate(`(() => {
        const b = ${slotNode(21)}; b.scrollIntoView({block:'center', inline:'center'});
        const r = b.getBoundingClientRect(); return {x:r.x+r.width/2,y:r.y+r.height/2};
    })()`);
    await command("Input.dispatchMouseEvent", { type:"mousePressed", button:"left", clickCount:1, ...point });
    await command("Input.dispatchMouseEvent", { type:"mouseReleased", button:"left", clickCount:1, ...point });
    await screenshot("portal-mobile-input.png");
    await waitFor("document.querySelector('#status').textContent.includes('60')");
    assert.ok(await evaluate(`document.activeElement === ${slotNode(21)}`), "Customer slot receives keyboard focus");
    await key("ArrowRight", 39);
    await waitFor(`document.activeElement === ${slotNode(22)}`);
    await evaluate(`(() => {
        let start;
        ${slotNode(22)}.addEventListener('click', () => { start = performance.now(); }, {capture:true, once:true});
        const button = document.querySelector('#next');
        const observer = new MutationObserver(() => {
            if (!button.disabled) {
                const rendered = performance.now();
                const url = new URL("/portal/pricing/preview", location.origin).href;
                const request = performance.getEntriesByName(url, "resource").find(entry => entry.startTime >= start);
                window.portalQuoteTiming = {
                    total: Math.round(rendered - start),
                    beforeFetch: request && Math.round(request.startTime - start),
                    fetch: request && Math.round(request.responseEnd - request.startTime),
                    afterFetch: request && Math.round(rendered - request.responseEnd)
                };
                observer.disconnect();
            }
        });
        observer.observe(button, {attributes:true, attributeFilter:['disabled']});
    })()`);
    await key("Enter", 13);
    await waitFor("!document.querySelector('#next').disabled");
    const timing = await evaluate("window.portalQuoteTiming");
    const portalMs = timing.total;
    console.log(`AZ-021 Chrome selection to quote including debounce: ${portalMs} ms; ${JSON.stringify(timing)}`);
    assert.ok(await evaluate("document.querySelector('#price').textContent.includes('Cọc')"));
    await evaluate("document.querySelector('#next').click()");
    await waitFor("location.pathname === '/portal/booking/confirm'");
    await command("Page.reload");
    await waitFor("document.querySelector('a[href^=\"/portal/search?draft=\"]')");
    await evaluate("document.querySelector('a[href^=\"/portal/search?draft=\"]').click()");
    await waitFor("location.pathname === '/portal/search' && document.querySelector('#next')?.disabled === false");
    await fieldPortal("#date", createDate);
    await waitFor(`${slotNode(4)}?.disabled`);
    await evaluate(`${slotNode(7)}.click()`);
    await evaluate(`(() => {
        const original = window.fetch;
        window.fetch = async (url, options) => {
            if (url !== '/portal/pricing/preview') return original(url, options);
            window.fetch = original;
            const response = await original(url, {...options, signal:undefined});
            await new Promise(resolve => window.releasePortalPreview = resolve);
            return response;
        };
        ${slotNode(9)}.click();
    })()`);
    await waitFor("typeof window.releasePortalPreview === 'function'");
    await fieldPortal("#date", tomorrow);
    await evaluate("window.releasePortalPreview()");
    await waitFor(`${slotNode(21)} && !${slotNode(21)}.disabled`);
    assert.ok(await evaluate("document.querySelector('#next').disabled && !document.querySelector('#price').textContent"));
    await command("Emulation.setTouchEmulationEnabled", { enabled: true, maxTouchPoints: 1 });
    const touch = await evaluate(`(() => {
        const button = ${slotNode(21)};
        button.scrollIntoView({block:'center', inline:'center'});
        const rect = button.getBoundingClientRect();
        return {x:rect.x+rect.width/2, y:rect.y+rect.height/2};
    })()`);
    await command("Input.dispatchTouchEvent", { type: "touchStart", touchPoints: [touch] });
    await command("Input.dispatchTouchEvent", { type: "touchEnd", touchPoints: [] });
    await waitFor("document.querySelector('#status').textContent.includes('60')");
    await command("Emulation.setTouchEmulationEnabled", { enabled: false });
    await navigate("/portal/booking/confirm?draft=unknown", "/portal/booking/confirm");
    assert.ok(await evaluate("document.body.textContent.includes('hết hạn')"));
    const sink = process.env.AEROZONE_BROWSER_SMS_SINK;
    if (sink) {
        async function open(date, width, branchChoice = branch, phone = "0900000001") {
            await viewport(width);
            await navigate("/portal/search");
            await fieldPortal("#branch", String(branchChoice));
            await fieldPortal("#date", date);
            const first = branchChoice === branch ? slotNode(21)
                : "document.querySelector('button[data-court][data-index=\"21\"]:not(:disabled)')";
            await waitFor(`${first} && !${first}.disabled`);
            await evaluate(`(() => {const first = ${first}; first.click();
                document.querySelector('button[data-court="' + first.dataset.court + '"][data-index="22"]').click();})()`);
            await waitFor("!document.querySelector('#next').disabled");
            await evaluate("document.querySelector('#next').click()");
            await waitFor("location.pathname === '/portal/booking/confirm' && document.querySelector('[data-portal-confirm]')");
            assert.ok(await evaluate("document.documentElement.scrollWidth <= innerWidth && !document.querySelector('[name=updatePhone]').checked"));
            assert.equal(await evaluate("document.querySelector('[name=phone]').value"), phone);
        }
        const fill = (name, value) => evaluate(`document.querySelector('[data-portal-confirm] [name=${name}]').value = ${JSON.stringify(value)}`);
        const submit = () => evaluate("document.querySelector('[data-confirm-booking]').click()");
        const committed = () => waitFor("location.pathname === '/portal/booking/receipt' && document.body.textContent.includes('BK')");
        await open(tomorrow, 1280);
        await fill("phone", "0900000002");
        await submit();
        await committed();
        const later = days => new Date(Date.parse(createDate + "T00:00:00Z") + days * 86400000).toISOString().slice(0, 10);
        await open(later(40), 820);
        await evaluate("document.querySelector('[name=updatePhone]').click()");
        await submit();
        await committed();

        await open(later(41), 390);
        await fill("phone", "0987654987");
        await fill("notes", "Giữ ghi chú khi xác minh");
        await evaluate("document.querySelector('[name=updatePhone]').click()");
        await fill("password", process.env.AEROZONE_BROWSER_FIXTURE_PASSWORD);
        await evaluate("document.querySelector('[formaction=\"/portal/booking/contact/send\"]').click()");
        await waitFor("document.body.textContent.includes('Mã SMS hết hạn')");
        assert.equal(await evaluate("document.querySelector('[name=notes]').value"), "Giữ ghi chú khi xác minh");
        const code = (await readFile(sink, "utf8")).trim();
        assert.ok(/^\d{6}$/.test(code));
        assert.equal(await evaluate("document.querySelector('[name=code]').value"), "");
        await fill("code", code === "000000" ? "000001" : "000000");
        await submit();
        await waitFor("document.querySelector('[role=alert]')?.textContent.includes('Mã xác minh')");
        await fill("code", code);
        const pendingKey = await evaluate("document.querySelector('[name=requestKey]').value");
        // Discard the confirmation response and recover through a new authenticated request.
        await evaluate(`(async () => {
            const form = document.querySelector('[data-portal-confirm]');
            await fetch(form.action, {method:'POST', body:new URLSearchParams(new FormData(form)), redirect:'manual'});
            return true;
        })()`);
        const receipt = "/portal/booking/receipt?key=" + pendingKey;
        await navigate(receipt, "/account/login");
        await login("customer1");
        await navigate(receipt, "/portal/booking/receipt");
        await committed();
        console.log("AZ-022 Chrome passed 1280/820/390 px, snapshot, verified phone, SMS retry and authorized recovery.");
        const expired = process.env.AEROZONE_BROWSER_EXPIRED_QR_ID;
        if (expired) {
            const zero = process.env.AEROZONE_BROWSER_NO_DEPOSIT_ID;
            await navigate("/portal/bookings/" + expired);
            assert.ok(await evaluate("document.body.textContent.includes('Đã hết hạn giữ sân') && !document.querySelector('.portal-payment-qr')"));
            assert.equal(await evaluate(`fetch("/portal/bookings/${expired}/qr.png").then(r => r.status)`), 404);
            await navigate("/portal/bookings/" + zero);
            assert.ok(await evaluate("document.body.textContent.includes('không yêu cầu đặt cọc') && !document.querySelector('.portal-payment-qr')"));

            const foreign = Number(process.env.AEROZONE_BROWSER_FOREIGN_BRANCH);
            await open(later(42), 820, foreign, "0987654987");
            assert.ok(await evaluate("!document.querySelector('[value=BankTransfer]') && document.querySelector('[value=PayAtCounter]').checked"));
            await open(later(43), 1280, branch, "0987654987");
            const counter = "document.querySelector('[value=PayAtCounter]')";
            await evaluate(`${counter}.focus()`);
            await key("ArrowRight", 39);
            await waitFor("document.activeElement.value === 'BankTransfer' && document.activeElement.checked");
            const bankKey = await evaluate("document.querySelector('[name=requestKey]').value");
            await evaluate(`(async () => {
                const form = document.querySelector('[data-portal-confirm]');
                await fetch(form.action, {method:'POST', body:new URLSearchParams(new FormData(form)), redirect:'manual'});
                return true;
            })()`);
            const bankReceipt = "/portal/booking/receipt?key=" + bankKey;
            await navigate(bankReceipt, "/portal/booking/receipt");
            await waitFor("document.querySelector('.portal-payment-qr')?.naturalWidth > 0");
            const target = await evaluate("new URL(document.querySelector('.portal-payment-qr').src).pathname");
            for (const width of [1280, 820, 390]) {
                await viewport(width);
                assert.ok(await evaluate(`(() => {
                    const img = document.querySelector('.portal-payment-qr');
                    const rect = img.getBoundingClientRect();
                    return rect.width >= 230 && rect.right <= innerWidth &&
                        document.documentElement.scrollWidth <= innerWidth &&
                        /^AZ[0123456789ABCDEFGHJKMNPQRSTVWXYZ]{8}$/.test(document.querySelector('[data-payment-reference]').value) &&
                        document.body.textContent.includes('AeroZone Fixture') && document.body.textContent.includes('Chờ cọc') &&
                        !document.body.textContent.includes('Đã nhận cọc');
                })()`));
            }
            await command("Browser.grantPermissions", { origin: await evaluate("location.origin"), permissions: ["clipboardReadWrite", "clipboardSanitizedWrite"] });
            const expected = await evaluate(`(() => {
                const write = navigator.clipboard.writeText.bind(navigator.clipboard);
                navigator.clipboard.writeText = async text => {
                    await write(text);
                    window.copiedPayRef = text;
                };
                return document.querySelector('[data-payment-reference]').value;
            })()`);
            await evaluate("document.querySelector('[data-copy-payment-reference]').focus()");
            await key("Enter", 13);
            await waitFor("document.querySelector('[data-copy-payment-feedback]').textContent.includes('Đã sao chép')");
            assert.equal(await evaluate("window.copiedPayRef"), expected);
            await screenshot("portal-vietqr-390.png");
            await command("Page.reload");
            await waitFor("document.querySelector('.portal-payment-qr')?.naturalWidth > 0");
            await login("customer2");
            assert.equal(await evaluate(`fetch(${JSON.stringify(target)}).then(r => r.status)`), 404);
            assert.equal(await evaluate(`fetch(${JSON.stringify(target.replace("/qr.png", ""))}).then(r => r.status)`), 404);
            console.log("AZ-023 Chrome passed 1280/820/390 px, method keyboard selection, fallback, QR, copy, expiry, recovery and ownership.");
        }
    }
    await viewport(1280);
    assert.ok(portalMs < 500, `Customer quote took ${portalMs} ms`);
}
