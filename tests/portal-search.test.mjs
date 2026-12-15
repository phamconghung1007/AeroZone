import test from "node:test";
import assert from "node:assert/strict";
import { selectInterval } from "../src/AeroZone.Web/wwwroot/js/portal-search.mjs";

test("selection extends and shrinks in either direction from the anchor", () => {
    const slots = Array(36).fill("free");
    const initial = selectInterval(null, 2, 30, slots);
    const extended = selectInterval(initial, 2, 35, slots);
    assert.deepEqual(extended, { court: 2, anchor: 30, first: 30, last: 35 });
    assert.equal(selectInterval(extended, 2, 31, slots).last, 31);
    assert.equal(selectInterval(extended, 2, 26, slots).first, 26);
});

test("court switches clear the previous anchor and occupied intervals cannot be crossed", () => {
    const slots = ["free", "free", "occupied", "free"];
    const initial = selectInterval(null, 1, 0, slots);
    assert.equal(selectInterval(initial, 1, 2, slots), initial);
    assert.equal(selectInterval(initial, 1, 3, slots), null);
    assert.deepEqual(selectInterval(initial, 5, 3, slots), { court: 5, first: 3, last: 3, anchor: 3 });
});
