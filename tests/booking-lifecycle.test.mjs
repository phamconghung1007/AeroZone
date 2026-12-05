import assert from "node:assert/strict";
import test from "node:test";
import { committedLifecycle, formatLifecycleMoney, lifecycleOutcome, paymentHistoryLine, settlementMessage, validDepositAmount } from "../src/AeroZone.Web/wwwroot/js/booking-lifecycle.mjs";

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

const settlement = {
    ...deposit, status: "CheckedIn", remainingSettlement: "178000", checkedInAt: "2026-12-04T16:00:00",
    settlement: { operation: "CompleteBooking", completedByRequest: false, completionTime: null, pointDelta: 0, pointTransactionId: null },
    loyalty: { completedAt: null, totalPoints: 480, membershipTier: "Thường" }
};

test("partial settlement keeps the committed payment separate from the booking's later completion", () => {
    const replay = { ...settlement, status: "Completed", remainingSettlement: "0" };
    assert.equal(committedLifecycle(replay, 8, "complete", { amount: "20000", paymentMethod: "Cash" }), replay);
    assert.match(settlementMessage(settlement), /vẫn Đã check-in.*178\.000/);
    assert.match(settlementMessage(replay), /chỉ ghi khoản thu/);
    assert.throws(() => committedLifecycle({ ...settlement, payment: null }, 8, "complete"));
});

test("zero-payment receipt can confirm completion after reload and identifies any earned points", () => {
    const time = "2026-12-04T16:30:00";
    const zero = { ...settlement, status: "Completed", payment: null, remainingSettlement: "0",
        settlement: { ...settlement.settlement, completedByRequest: true, completionTime: time, pointDelta: 25, pointTransactionId: 3 },
        loyalty: { completedAt: time, totalPoints: 505, membershipTier: "Bạc" } };
    assert.equal(committedLifecycle(zero, 8, "complete"), zero);
    assert.equal(committedLifecycle(zero, 8, "complete", { idempotencyKey: "stablekey" }), zero);
    assert.throws(() => committedLifecycle({ ...zero, payment: deposit.payment }, 8, "complete", { idempotencyKey: "stablekey" }));
    assert.throws(() => committedLifecycle({ ...zero, settlement: { ...zero.settlement, pointTransactionId: null } }, 8, "complete"));
    assert.match(settlementMessage(zero), /Đã hoàn tất.*\+25.*505.*Bạc/);
    assert.doesNotMatch(settlementMessage(zero), /Phiếu/);
});

test("an adjustment acknowledgement requires a Final payment and the dedicated operation", () => {
    const adjustment = { ...settlement, status: "Completed",
        settlement: { ...settlement.settlement, operation: "AdjustCompletedPayment", pointDelta: 1, pointTransactionId: 4 } };
    assert.equal(committedLifecycle(adjustment, 8, "completed-adjustments"), adjustment);
    assert.throws(() => committedLifecycle(adjustment, 8, "complete"));
    assert.throws(() => committedLifecycle({ ...adjustment, payment: null }, 8, "completed-adjustments"));
    assert.match(settlementMessage(adjustment), /Đã ghi điều chỉnh.*\+1/);
});
