import assert from "node:assert/strict";
import test from "node:test";
import { onlineReceiptUrl } from "../src/AeroZone.Web/wwwroot/js/portal-confirm.mjs";

test("confirmation recovery uses only the opaque request key and a same-origin receipt route", () => {
    const key = "ab012345".repeat(6);
    assert.equal(onlineReceiptUrl(key), "/portal/booking/receipt?key=" + key);
    for (const invalid of [null, "", key + "\n", key.slice(1), key.toUpperCase(), "https://example.invalid/?phone=0123456789#xx"]) {
        assert.equal(onlineReceiptUrl(invalid), null);
    }
});
