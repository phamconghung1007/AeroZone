import { bookingKey } from "./booking-request.mjs";

const storagePrefix = "aerozone:finance:";
const unresolved = "Chưa xác định kết quả. Kiểm tra biên nhận và đối soát khoản thực trả trước khi thao tác lại.";
const operations = {
    approve: "ApproveRefund", reject: "RejectRefund", settle: "SettleRefund",
    cancel: "CancelBooking", print: "PrintInvoice", request: "RequestRefund"
};
const payloads = new Map();

export function financialReceipt(result, scope, action) {
    const receipt = result?.receipt;
    if (!receipt || typeof result.isReplay !== "boolean" || receipt.operation !== operations[action] ||
        typeof receipt.recordedAt !== "string" || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}$/.test(receipt.recordedAt))
        return null;
    const id = Number(scope.split("-").at(-1));
    const isId = value => Number.isSafeInteger(value) && value > 0;
    const booking = isId(receipt.bookingId) && receipt.bankTransactionId === null;
    const bankId = receipt.bankTransactionId;
    const bank = receipt.bookingId === null && (isId(bankId) || typeof bankId === "string" &&
        /^[1-9]\d{0,18}$/.test(bankId) && BigInt(bankId) <= 9223372036854775807n);
    if (!(booking || bank) ||
        (["approve", "reject", "settle"].includes(action) ? receipt.refundId !== id : receipt.bookingId !== id))
        return null;
    const status = ({ 1: "Pending", 2: "Approved", 3: "Completed", 4: "Rejected" }[receipt.refundStatus] ?? receipt.refundStatus);
    switch (action) {
        case "cancel":
            return receipt.paymentId === null && (receipt.refundId === null && status === null ||
                isId(receipt.refundId) && status === "Pending") ? receipt : null;
        case "request":
            return isId(receipt.refundId) && receipt.paymentId === null && status === "Pending" ? receipt : null;
        case "approve":
            return receipt.paymentId === null && status === "Approved" ? receipt : null;
        case "reject":
            return receipt.paymentId === null && status === "Rejected" ? receipt : null;
        case "settle":
            return status === "Completed" && (booking ? isId(receipt.paymentId) : receipt.paymentId === null) ? receipt : null;
        case "print":
            return isId(receipt.printNumber) && receipt.refundId === null && receipt.paymentId === null &&
                /^[A-Za-z0-9+/]{11}=$/.test(receipt.printRowVersion ?? "") && /^\d{1,18}$/.test(receipt.printReserved ?? "") ? receipt : null;
        default:
            return null;
    }
}

export const currentFinancialKey = (pending, result) => pending?.key === result.key;

function pending(scope) {
    try {
        const record = JSON.parse(sessionStorage.getItem(storagePrefix + scope));
        if (record && Object.hasOwn(operations, record.action) && /^[0-9a-f]{32}$/.test(record.key)) return record;
    } catch {
        // Chrome may disallow session storage. The current tab still keeps its recovery key.
    }
    return payloads.get(scope)?.record ?? null;
}

function clear(scope, record) {
    if (!currentFinancialKey(pending(scope), record)) return false;
    try { sessionStorage.removeItem(storagePrefix + scope); } catch { /* storage unavailable */ }
    payloads.delete(scope);
    return true;
}

export function mountFinancialActions(root, cancelled) {
    const forms = [...root.querySelectorAll("form[data-financial-form]")];
    for (const form of forms) {
        if (form.dataset.mounted) continue;
        form.dataset.mounted = "true";
        const scope = form.dataset.recoveryScope;
        const actionUrl = new URL(form.action);
        const action = actionUrl.pathname.split("/").at(-1);
        const status = form.querySelector("[data-financial-status]");
        const recover = form.querySelector("[data-financial-recover]");
        const submit = form.querySelector('button[type="submit"]');
        const method = form.querySelector("[data-payout-method]");
        const sender = form.querySelector("[data-sender]");
        const print = form.querySelector("[data-invoice-print]");
        const token = form.querySelector('input[name="__RequestVerificationToken"]');
        let sending = false;

        function refresh() {
            const active = pending(scope);
            const original = active?.action === action;
            const exactPayload = payloads.get(scope)?.record.key === active?.key;
            if (submit) submit.disabled = sending || Boolean(active && !(original && exactPayload));
            recover.hidden = form.hasAttribute("data-recovery-only") ? !active : !original;
            recover.disabled = sending;
        }

        const sync = () => form.dispatchEvent(new CustomEvent("financial-change", { bubbles: true }));
        root.addEventListener("financial-change", refresh);
        if (pending(scope)) status.textContent = unresolved;
        refresh();
        method?.addEventListener("change", () => {
            sender.disabled = method.value !== "BankTransfer";
            sender.hidden = sender.disabled;
        });
        print?.addEventListener("click", () => window.print());

        async function send(record, body, recovery, retry = false) {
            sending = true;
            sync();
            try {
                const path = recovery && form.hasAttribute("data-recovery-only")
                    ? actionUrl.pathname.replace(/[^/]+$/, record.action) : actionUrl.pathname;
                const response = await fetch(path + (recovery ? "/receipt" : ""), {
                    method: "POST", body, credentials: "same-origin", cache: "no-store",
                    headers: { Accept: "application/json" }
                });
                const result = await response.json();
                if (!currentFinancialKey(pending(scope), record)) return;
                if (!response.ok) {
                    if (recovery || retry || response.status >= 500 || result.code === "BKG_COMMIT_UNKNOWN") {
                        status.textContent = unresolved;
                        if (submit && pending(scope)?.key === record.key) submit.textContent = "Gửi lại đúng yêu cầu đang chờ";
                        return;
                    }
                    clear(scope, record);
                    status.textContent = response.status === 429
                        ? `Vui lòng thử lại sau ${response.headers.get("Retry-After") ?? "60"} giây.`
                        : result.detail ?? "Chưa lưu thay đổi.";
                    if (result.code === "BKG_STALE") {
                        status.textContent += " Tải lại để xem số tiền và xác nhận lại.";
                        submit.hidden = true;
                    }
                    return;
                }
                const receipt = financialReceipt(result, scope, record.action);
                if (!receipt) throw new Error("Unexpected financial receipt");
                if (!clear(scope, record)) return;
                switch (form.dataset.result) {
                    case "print":
                        if (({ 1: "A5", 2: "Thermal80" }[receipt.printFormat] ?? receipt.printFormat) !== form.elements.namedItem("format").value) {
                            status.textContent = "Đã tìm thấy lần phát hành. Hãy mở đúng khổ giấy để kiểm tra phiếu.";
                            break;
                        }
                        if (receipt.printRowVersion !== form.elements.namedItem("rowVersion").value ||
                            receipt.printReserved !== form.elements.namedItem("previewReserved").value) {
                            status.textContent = "Đã tìm thấy lần phát hành trước. Dữ liệu đã thay đổi, hãy kiểm tra rồi phát hành phiếu mới.";
                            break;
                        }
                        document.querySelector("[data-invoice-copy]").textContent = receipt.printNumber > 1 ? "BẢN IN LẠI" : "Bản phát hành";
                        document.querySelector("[data-invoice-time]").textContent = receipt.recordedAt.replace("T", " ");
                        print.hidden = false;
                        status.textContent = "Đã ghi nhận lần phát hành phiếu.";
                        break;
                    case "refund":
                        window.location.reload();
                        break;
                    case "request":
                        window.location.assign(`/ops/refunds/${receipt.refundId}`);
                        break;
                    case "cancel":
                        status.textContent = receipt.refundId ? "Đã hủy đơn, yêu cầu hoàn đang chờ duyệt." : "Đã hủy đơn.";
                        if (submit) submit.hidden = true;
                        cancelled?.(receipt);
                        break;
                }
            } catch {
                if (pending(scope)?.key === record.key) {
                    status.textContent = unresolved;
                    if (submit) submit.textContent = "Gửi lại đúng yêu cầu đang chờ";
                }
            } finally {
                sending = false;
                sync();
            }
        }

        form.addEventListener("submit", event => {
            event.preventDefault();
            if (sending || !submit) return;
            const old = pending(scope);
            if (old && (old.action !== action || payloads.get(scope)?.record.key !== old.key)) return;
            const record = old ?? { action, key: bookingKey(crypto) };
            const body = old ? payloads.get(scope).body : new FormData(form);
            body.set("idempotencyKey", record.key);
            if (!old) {
                payloads.set(scope, { record, body });
                try { sessionStorage.setItem(storagePrefix + scope, JSON.stringify(record)); } catch { /* in-memory recovery */ }
            }
            void send(record, body, false, Boolean(old));
        });

        recover.addEventListener("click", () => {
            const record = pending(scope);
            if (sending || !record || record.action !== action && !form.hasAttribute("data-recovery-only")) return;
            const body = new FormData();
            body.set("idempotencyKey", record.key);
            body.set("__RequestVerificationToken", token.value);
            void send(record, body, true);
        });
    }
}

if (typeof document !== "undefined") mountFinancialActions(document);
