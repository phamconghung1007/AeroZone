import assert from "node:assert/strict";
import test from "node:test";
import { bookingTime, createPreviewRequest, knownRejection } from "../src/AeroZone.Web/wwwroot/js/recurring-bookings.mjs";

test("WalkIn uses server interval and shows next midnight as 24:00", () => {
    assert.equal(bookingTime("2026-12-09T17:00:00", "2026-12-09T18:00:00"), "09/12/2026 · 17:00–18:00");
    assert.equal(bookingTime("2026-12-09T23:00:00", "2026-12-10T00:00:00"), "09/12/2026 · 23:00–24:00");
});

test("older availability or preview cannot update a newer request", () => {
    const preview = createPreviewRequest();
    const older = preview.start();
    const newer = preview.start();
    assert.equal(older.signal.aborted, true);
    assert.equal(older.current(), false);
    assert.equal(newer.current(), true);
    preview.cancel();
    assert.equal(newer.current(), false);
});

test("confirmed interval changes allow re-preview while uncertainty preserves the key", () => {
    for (const code of ["BKG_STALE", "BKG_WALKIN_CHANGED", "FIX_ALL_CONFLICT", "FIX_DUPLICATE"])
        assert.equal(knownRejection({ status: 409, code }), true);
    for (const error of [{}, { status: 500 }, { status: 409, code: "BKG_COMMIT_UNKNOWN" },
        { status: 409, code: "BKG_CONCURRENCY" }, { status: 422, code: "VAL_CSRF" }])
        assert.equal(knownRejection(error), false);
});
