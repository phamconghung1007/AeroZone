import assert from "node:assert/strict";
import test from "node:test";
import { committedLifecycle, formatLifecycleMoney, lifecycleOutcome, paymentHistoryLine, validDepositAmount } from "../src/AeroZone.Web/wwwroot/js/booking-lifecycle.mjs";

const deposit = { bookingId: 8, bookingCode: "BK-DEMO", rowVersion: "AAAAAAAAAAE=", status: "Pending", isReplay: true,
    finalAmount: "198000", depositAmount: "60000", paidAmount: "20000", reservedRefund: "0", remainingDeposit: "40000",
    maximumCollectible: "178000", checkedInAt: null, payment: { id: 1, amount: "20000", method: "Cash", receivedAt: "2026-12-04T16:30:00" } };

test("collects only exact positive whole VND within the stored gross cap", () => {
    for (const amount of ["", "0", "-1", "1.5", "1e2", " 1", "1,000", "١", "1000000000000000000"])
        assert.equal(validDepositAmount(amount, "999999999999999999"), false);
    assert.equal(validDepositAmount("198001", "198000"), false);
    assert.equal(validDepositAmount("198000", "198000"), true);
    assert.equal(validDepositAmount("999999999999999999", "999999999999999999"), true);
    assert.match(formatLifecycleMoney("999999999999999999"), /999[.]999[.]999[.]999[.]999[.]999/);
});

test("validates immutable payment separately from the latest booking summary", () => {
    const persisted = { ...deposit, status: "Confirmed", paidAmount: "60000", remainingDeposit: "0" };
    assert.equal(committedLifecycle(persisted, 8, "deposit", { amount: "020000", paymentMethod: "Cash" }), persisted);
    for (const reply of [{ ...deposit, payment: null }, { ...deposit, rowVersion: null }, { ...deposit, bookingId: 9 },
        { ...deposit, payment: { ...deposit.payment, amount: "20001" } }, { ...deposit, paidAmount: 20_000 }])
        assert.throws(() => committedLifecycle(reply, 8, "deposit", { amount: "20000", paymentMethod: "Cash" }));
});

test("does not accept a check-in acknowledgement without a persisted timestamp", () => {
    const result = { ...deposit, status: "CheckedIn", payment: null, checkedInAt: "2026-12-04T16:30:00" };
    assert.equal(committedLifecycle(result, 8, "check-in"), result);
    assert.throws(() => committedLifecycle({ ...result, checkedInAt: null }, 8, "check-in"));
    assert.throws(() => committedLifecycle({ ...result, payment: deposit.payment }, 8, "check-in"));
});

test("transport, malformed conflict, rate limit and unknown commit retain the operation", () => {
    for (const response of [new TypeError("Network failed"), { status: 409 }, { status: 429 }, { status: 500 },
        { status: 409, code: "BKG_COMMIT_UNKNOWN" }, { status: 409, code: "IDEMPOTENCY_CONFLICT" }])
        assert.equal(lifecycleOutcome(response), "unknown");
    assert.equal(lifecycleOutcome({ status: 409, code: "BKG_STALE" }), "refresh");
    assert.equal(lifecycleOutcome({ status: 422, code: "PAY_BANK_EVIDENCE" }), "rejected");
    assert.equal(lifecycleOutcome({ status: 403, code: "BKG_FORBIDDEN" }), "denied");
});

test("payment history distinguishes recorded collections from refunds", () => {
    const payment = deposit.payment;
    assert.match(paymentHistoryLine({ ...payment, type: "Deposit" }), /Cọc · 20\.000/);
    assert.match(paymentHistoryLine({ ...payment, type: "Final" }), /Thanh toán cuối · 20\.000/);
    assert.match(paymentHistoryLine({ ...payment, type: "Refund" }), /Hoàn tiền · −20\.000/);
});
