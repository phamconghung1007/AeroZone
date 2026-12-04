import { test } from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { webcrypto } from "node:crypto";
import { bookingKey, bookingResponse, committedBooking, QUOTE_DELAY, submissionOutcome, warnBeforeLeaving } from "../src/AeroZone.Web/wwwroot/js/booking-request.mjs";
import { createLatestRequest } from "../src/AeroZone.Web/wwwroot/js/schedule-rules.mjs";

test("request keys are 128-bit lowercase hexadecimal", () => {
    const a = bookingKey(webcrypto);
    assert.match(a, /^[a-f0-9]{32}$/);
    assert.notEqual(bookingKey(webcrypto), a);
    assert.equal(QUOTE_DELAY, 250);
});

test("transport, unknown commit and rate limits preserve a recoverable outcome", () => {
    assert.equal(submissionOutcome(new TypeError("Network failed")), "unknown");
    assert.equal(submissionOutcome({ status: 500 }), "unknown");
    assert.equal(submissionOutcome({ status: 409, code: "BKG_COMMIT_UNKNOWN" }), "unknown");
    assert.equal(submissionOutcome({ status: 429 }), "retry");
    assert.equal(submissionOutcome({ status: 422, code: "VAL_CSRF" }), "retry");
    assert.equal(submissionOutcome({ status: 409, code: "IDEMPOTENCY_CONFLICT" }), "key-conflict");
    assert.equal(submissionOutcome({ status: 409, code: "BKG_OVERLAP" }), "rejected");
    assert.equal(submissionOutcome({ status: 422, code: "BKG_GAP_30" }), "rejected");
    assert.equal(submissionOutcome({ status: 401 }), "denied");
    assert.equal(submissionOutcome({ status: 403 }), "denied");
});

test("recovery sends the same fields and key with antiforgery", async () => {
    const captured = [];
    const payload = Object.freeze({ courtId: 11, requestKey: "fixedkey", notes: "fixture", __RequestVerificationToken: "test-token" });
    const request = async (url, options) => {
        assert.equal(url, "/ops/bookings");
        assert.equal(options.method, "POST");
        assert.equal(options.redirect, "error");
        assert.equal(options.cache, "no-store");
        assert.equal(options.credentials, "same-origin");
        captured.push(options.body.toString());
        if (captured.length === 1) throw new TypeError("response lost");
        return Response.json({ id: 7, code: "BK20261209-001", isReplay: true });
    };
    await assert.rejects(bookingResponse("/ops/bookings", { data: payload }, request), TypeError);
    assert.equal((await bookingResponse("/ops/bookings", { data: payload }, request)).isReplay, true);
    assert.equal(captured[0], captured[1]);
    assert.equal(new URLSearchParams(captured[1]).get("requestKey"), "fixedkey");
    assert.equal(new URLSearchParams(captured[1]).get("__RequestVerificationToken"), "test-token");
});

test("stale customer and price results are independently discarded", async () => {
    const search = createLatestRequest();
    const preview = createLatestRequest();
    const displayed = [];
    const reject = error => { throw error; };
    let finish;
    let signal;
    const old = preview.run(value => new Promise(resolve => {
        signal = value;
        finish = resolve;
    }), value => displayed.push(value), reject);
    await search.run(async () => "selected customer", value => displayed.push(value), reject);
    await preview.run(async () => "new quote", value => displayed.push(value), reject);
    assert.equal(signal.aborted, true);
    finish("obsolete quote");
    await old;
    assert.deepEqual(displayed, ["selected customer", "new quote"]);
});

test("structured errors retain field and retry metadata and reject login HTML", async () => {
    await assert.rejects(bookingResponse("/api/pricing/preview", {}, async () => Response.json(
        { code: "BKG_GAP_30", detail: "Khoảng trống 30 phút.", field: "end" },
        { status: 422, headers: { "content-type": "application/problem+json" } })),
    { status: 422, code: "BKG_GAP_30", field: "end" });
    await assert.rejects(bookingResponse("/ops/bookings", {}, async () => new Response(null,
        { status: 429, headers: { "retry-after": "12" } })), { status: 429, retryAfter: "12" });
    await assert.rejects(bookingResponse("/api/customers/search", {}, async () => new Response("<form>login</form>",
        { headers: { "content-type": "text/html" } })), /Unexpected booking response/);
    const source = await readFile(new URL("../src/AeroZone.Web/wwwroot/js/booking-form.mjs", import.meta.url), "utf8");
    assert.doesNotMatch(source, /innerHTML|outerHTML|insertAdjacentHTML|localStorage|sessionStorage|Math\.random/);
});

test("unrecognized error responses cannot discard the same-key draft", async () => {
    for (const status of [404, 409, 422]) {
        await assert.rejects(bookingResponse("/ops/bookings", {}, async () =>
            new Response("<p>Gateway error</p>", { status, headers: { "content-type": "text/html" } })),
        error => submissionOutcome(error) === "unknown");
    }
    assert.equal(submissionOutcome({ status: 409, code: "UNRECOGNIZED" }), "unknown");
});

test("booking confirmation is validated before closing the form or selecting a grid", () => {
    const context = { branchId: 1, courtId: 8, date: "2026-12-09" };
    const saved = { id: 2, code: "BK20261209-001", status: "Pending", isReplay: false,
        court: { branchId: 1, id: 8 }, start: "2026-12-09T16:30:00",
        originalAmount: 220000, discountPercent: 10, finalAmount: 198000, depositAmount: 60000 };
    assert.equal(committedBooking(saved, context), saved);
    assert.throws(() => committedBooking({ id: 2, code: saved.code }, context), /Unexpected booking confirmation/);
    assert.throws(() => committedBooking({ ...saved, court: { branchId: 2, id: 8 } }, context), /Unexpected booking confirmation/);
    assert.throws(() => committedBooking({ ...saved, finalAmount: "198000" }, context), /Unexpected booking confirmation/);
    const replay = { ...saved, isReplay: true, status: "Cancelled" };
    assert.equal(committedBooking(replay, context), replay);
});

test("unresolved navigation asks the browser for its standard unload confirmation", () => {
    const event = { returnValue: undefined, prevented: false, preventDefault() { this.prevented = true; } };
    warnBeforeLeaving(event);
    assert.equal(event.prevented, true);
    assert.equal(event.returnValue, "");
});
