import { test } from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import {
    SLOT_COUNT, buildColumns, createLatestRequest, isPastSlot, nextTarget, paymentLabelKey,
    requestJson, shiftDate, slotTime, vietnamDate
} from "../src/AeroZone.Web/wwwroot/js/schedule-rules.mjs";

const booking = {
    id: 1, courtId: 7, startSlot: 32, spanSlots: 4, status: "Pending",
    final: 200000, paid: 0, deposit: 60000, reservedRefund: 0
};
const day = {
    branchId: 1, date: "2026-12-04", serverNow: "2026-12-04T06:00:00+07:00",
    openMinute: 360, closeMinute: 1440, slotMinutes: 30,
    courts: [{ id: 7, name: "Sân", type: "Standard" }], bookings: [booking]
};

test("36 half-hours and a single logical booking through local midnight", () => {
    const [court] = buildColumns(day, 1, day.date);
    assert.equal(court.slots.length, SLOT_COUNT);
    assert.deepEqual(court.slots.slice(32), Array(4).fill(booking));
    assert.equal(new Set(court.slots.filter(Boolean)).size, 1);
    assert.equal(slotTime(0), "06:00");
    assert.equal(slotTime(35), "23:30");
    assert.equal(slotTime(36), "24:00");
    assert.deepEqual(buildColumns({ ...day, courts: [], bookings: [] }, 1, day.date), []);
    assert.throws(() => buildColumns(day, 2, day.date));
    assert.throws(() => buildColumns({ ...day, bookings: [{ ...booking, spanSlots: 5 }] }, 1, day.date));
    assert.throws(() => buildColumns({ ...day, bookings: [booking, { ...booking, id: 2, startSlot: 33, spanSlots: 2 }] }, 1, day.date));
    assert.throws(() => buildColumns({ ...day, bookings: [{ ...booking, status: "constructor" }] }, 1, day.date));
});

test("Vietnam date navigation and past boundary never use the browser timezone", () => {
    assert.equal(shiftDate("2026-12-31", 1), "2027-01-01");
    assert.equal(shiftDate("2024-03-01", -1), "2024-02-29");
    assert.equal(shiftDate("2026-02-30", 0), null);
    assert.equal(shiftDate("0001-01-01", -1), null);
    assert.equal(shiftDate("9999-12-30", 1), null);
    const now = Date.parse(day.serverNow);
    assert.equal(isPastSlot(day.date, 0, now), false);
    assert.equal(isPastSlot(day.date, 0, now, 1), true);
    assert.equal(isPastSlot(day.date, 1, now, 30 * 60_000), false);
    assert.equal(isPastSlot(day.date, 1, now, 30 * 60_000 + 1000), true);
    assert.equal(isPastSlot("2026-12-03", 35, now), true);
    assert.equal(isPastSlot("2026-12-05", 0, now), false);
    assert.equal(vietnamDate(Date.parse("2026-12-04T23:59:59+07:00"), 1000), "2026-12-05");
});

test("keyboard movement skips past and covered slots and traverses booking blocks", () => {
    const cells = Array.from({ length: 2 }, () => Array(SLOT_COUNT).fill(null));
    const top = { col: 0, row: 0, span: 1 };
    const bottom = { col: 0, row: 7, span: 1 };
    const merged = { col: 0, row: 2, span: 4 };
    const nextCourt = { col: 1, row: 1, span: 3 };
    cells[0][0] = top;
    cells[0][7] = bottom;
    cells[0].fill(merged, 2, 6);
    cells[1].fill(nextCourt, 1, 4);
    assert.equal(nextTarget(cells, top, "ArrowDown"), merged);
    assert.equal(nextTarget(cells, merged, "ArrowDown"), bottom);
    assert.equal(nextTarget(cells, merged, "ArrowUp"), top);
    assert.equal(nextTarget(cells, merged, "ArrowRight"), nextCourt);
    assert.equal(nextTarget(cells, bottom, "ArrowDown"), null);
});

test("payment label uses the receipt snapshots and open refund reservations", () => {
    assert.equal(paymentLabelKey(booking), "PaymentNone");
    assert.equal(paymentLabelKey({ ...booking, final: 0 }), "PaymentNoCharge");
    assert.equal(paymentLabelKey({ ...booking, paid: 20000 }), "PaymentPartial");
    assert.equal(paymentLabelKey({ ...booking, paid: 60000 }), "PaymentDeposit");
    assert.equal(paymentLabelKey({ ...booking, paid: 200000 }), "PaymentFull");
    assert.equal(paymentLabelKey({ ...booking, paid: 60000, reservedRefund: 10000 }), "PaymentReserved");
    assert.equal(paymentLabelKey({ ...booking, final: 0, paid: 60000, reservedRefund: 10000 }), "PaymentReserved");
    assert.equal(paymentLabelKey({ ...booking, paid: 200000, reservedRefund: 10000 }), "PaymentReserved");
    assert.equal(paymentLabelKey({ ...booking, deposit: 0, paid: 20000 }), "PaymentPartial");
});

test("obsolete responses and cancellations never render or announce an error", async () => {
    const latest = createLatestRequest();
    const seen = [];
    const fail = error => seen.push(error.message);
    let signal, finish;
    const older = latest.run(value => {
        signal = value;
        return new Promise(resolve => { finish = resolve; });
    }, value => seen.push(value), fail);
    await latest.run(async () => "updated", value => seen.push(value), fail);
    assert.equal(signal.aborted, true);
    finish("obsolete");
    await older;
    const cancelled = latest.run(signal => new Promise((_, reject) => signal.addEventListener("abort",
        () => reject(new DOMException("Aborted", "AbortError")))), value => seen.push(value), fail);
    latest.cancel();
    await cancelled;
    await latest.run(async () => { throw new Error("network"); }, value => seen.push(value), fail);
    assert.deepEqual(seen, ["updated", "network"]);
});

test("JSON client rejects HTML, detects authorization loss and never follows a login redirect", async () => {
    await assert.rejects(requestJson("/api/schedule", undefined, async (_, options) => {
        assert.equal(options.redirect, "error");
        assert.equal(options.cache, "no-store");
        return new Response("<form>login</form>", { headers: { "content-type": "text/html" } });
    }), /Unexpected response/);
    await assert.rejects(requestJson("/api/schedule", undefined, async () =>
        new Response(null, { status: 403 })), { status: 403 });
});

test("approved background colors have AA contrast and renderer keeps network text out of HTML sinks", async () => {
    const css = await readFile(new URL("../src/AeroZone.Web/wwwroot/css/schedule.css", import.meta.url), "utf8");
    const source = await readFile(new URL("../src/AeroZone.Web/wwwroot/js/schedule-grid.mjs", import.meta.url), "utf8");
    assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|\beval\s*\(/);
    assert.match(source, /node\.textContent = text/);
    const linear = n => n <= .04045 ? n / 12.92 : ((n + .055) / 1.055) ** 2.4;
    const luminance = hex => (hex.length === 3 ? [...hex].map(c => c + c) : hex.match(/../g))
        .map(c => linear(Number.parseInt(c, 16) / 255))
        .reduce((sum, value, i) => sum + value * [.2126, .7152, .0722][i], 0);
    for (const [status, expected] of Object.entries({
        Pending: "F59E0B", Confirmed: "2563EB", CheckedIn: "10B981", Completed: "6B7280", NoShow: "EF4444"
    })) {
        const [, bg, fg] = css.match(new RegExp(`\\.status-${status} \\{ background: #(\\w+); color: #(\\w+);`));
        assert.equal(bg, expected);
        const [high, low] = [luminance(bg), luminance(fg)].sort((a, b) => b - a);
        assert.ok((high + .05) / (low + .05) >= 4.5, status);
    }
});
