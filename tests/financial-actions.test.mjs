import assert from "node:assert/strict";
import test from "node:test";
import { currentFinancialKey, financialReceipt } from "../src/AeroZone.Web/wwwroot/js/financial-actions.mjs";

const at = "2026-12-05T12:30:00";
const result = fields => ({
    isReplay: true,
    receipt: { recordedAt: at, bookingId: 14, bankTransactionId: null, refundId: 8, paymentId: null, ...fields }
});

test("cancel acknowledgement binds to booking and records a pending obligation", () => {
    const data = result({ operation: "CancelBooking", refundStatus: 1 });
    assert.deepEqual(financialReceipt(data, "cancel-14", "cancel"), data.receipt);
    assert.equal(financialReceipt(data, "cancel-15", "cancel"), null);
    assert.equal(financialReceipt(result({ ...data.receipt, refundStatus: 3 }), "cancel-14", "cancel"), null);
});

test("unpaid cancellation has neither a refund request nor a payout", () => {
    const data = result({ operation: "CancelBooking", refundId: null, refundStatus: null });
    assert.ok(financialReceipt(data, "cancel-14", "cancel"));
    assert.equal(financialReceipt(result({ ...data.receipt, paymentId: 5 }), "cancel-14", "cancel"), null);
});

test("approval receipt cannot be interpreted as payout", () => {
    const data = result({ operation: "ApproveRefund", refundStatus: 2 });
    assert.ok(financialReceipt(data, "refund-8", "approve"));
    assert.equal(financialReceipt(data, "refund-8", "settle"), null);
});

test("only outside-ledger settlement can recover with a null payment id", () => {
    const data = result({ operation: "SettleRefund", refundStatus: "Completed" });
    assert.equal(financialReceipt(data, "refund-8", "settle"), null);
    assert.ok(financialReceipt(result({ ...data.receipt, paymentId: 10 }), "refund-8", "settle"));
    assert.ok(financialReceipt(result({ ...data.receipt, bookingId: null, bankTransactionId: 2147483648 }), "refund-8", "settle"));
    assert.ok(financialReceipt(result({ ...data.receipt, bookingId: null, bankTransactionId: "9223372036854775807" }), "refund-8", "settle"));
    assert.equal(financialReceipt(result({ ...data.receipt, bookingId: null, bankTransactionId: "9223372036854775808" }), "refund-8", "settle"), null);
});

test("a missing or incomplete receipt keeps recovery unresolved", () => {
    for (const data of [null, { outcome: "missing" }, { receipt: {} }, { isReplay: false, receipt: { operation: "SettleRefund" } }])
        assert.equal(financialReceipt(data, "refund-8", "settle"), null);
});

test("a delayed response cannot clear the key of a newer unresolved operation", () => {
    const old = { key: "a", action: "approve" };
    const latest = { key: "b", action: "settle" };
    assert.equal(currentFinancialKey(latest, old), false);
    assert.equal(currentFinancialKey(latest, { ...latest }), true);
    assert.equal(currentFinancialKey(null, old), false);
});

test("print recovery preserves distinct committed copy numbers", () => {
    const first = result({ operation: "PrintInvoice", refundId: null, printNumber: 1,
        printRowVersion: "AAAAAAAAAAA=", printReserved: "0" });
    const second = result({ ...first.receipt, printNumber: 2 });
    assert.equal(financialReceipt(first, "print-14", "print").printNumber, 1);
    assert.equal(financialReceipt(second, "print-14", "print").printNumber, 2);
    assert.equal(financialReceipt(result({ ...first.receipt, printNumber: 0 }), "print-14", "print"), null);
});
