import assert from "node:assert/strict";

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
    await viewport(1280);
    assert.ok(portalMs < 500, `Customer quote took ${portalMs} ms`);
}
