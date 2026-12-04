import { bookingKey, bookingResponse, warnBeforeLeaving } from "./booking-request.mjs";

const storageKey = "aerozone.deposit.receipt.v1";
export const formatLifecycleMoney = value => `${BigInt(value).toLocaleString("vi-VN")} ₫`;
const money = formatLifecycleMoney;
const deduction = (a, b) => BigInt(a) > BigInt(b) ? BigInt(a) - BigInt(b) : 0n;
const dateTime = value => value ? value.replace("T", " ").slice(0, 19) : "—";
const unsignedMoney = /^\d{1,18}$/;
const paymentTypes = { Deposit: "Cọc", Final: "Thanh toán cuối", Refund: "Hoàn tiền" };

export function paymentHistoryLine(payment) {
    const amount = payment.type === "Refund" ? `−${money(payment.amount)}` : money(payment.amount);
    const method = payment.method === "Cash" ? "Tiền mặt" : "Chuyển khoản";
    return `#${payment.id} · ${paymentTypes[payment.type]} · ${amount} · ${method} · ${dateTime(payment.receivedAt)}`;
}

export function validDepositAmount(value, maximum) {
    return unsignedMoney.test(value) && unsignedMoney.test(maximum) && BigInt(value) > 0n && BigInt(value) <= BigInt(maximum);
}

export function lifecycleOutcome(error) {
    if (error.status === 401 || error.status === 403) return "denied";
    if (error.status === 409 && ["BKG_STALE", "BKG_INVALID_STATE", "PAY_INVALID_STATE"].includes(error.code)) return "refresh";
    if (error.status === 409 && ["PAY_DUPLICATE_TRANSFER", "PAY_LEDGER_INCONSISTENT"].includes(error.code)) return "rejected";
    if (error.status === 422 && ["VAL_FORMAT", "PAY_EXCEEDS", "PAY_BANK_EVIDENCE", "PAY_EVIDENCE_TIME"].includes(error.code)) return "rejected";
    return "unknown";
}

export function committedLifecycle(result, id, mode, expected = {}) {
    const recorded = result?.payment;
    if (result?.bookingId !== id || !result.bookingCode || typeof result.isReplay !== "boolean" ||
        !["Pending", "Confirmed", "CheckedIn", "Completed", "Cancelled", "NoShow"].includes(result.status) ||
        !/^[A-Za-z0-9+/]{11}=$/.test(result.rowVersion ?? "") ||
        !["finalAmount", "depositAmount", "paidAmount", "reservedRefund", "remainingDeposit", "maximumCollectible"].every(
            key => typeof result[key] === "string" && unsignedMoney.test(result[key]))) throw new Error("Incomplete lifecycle acknowledgement");
    if (mode === "deposit" && (!(recorded?.id > 0) || !Number.isInteger(recorded.id) ||
        typeof recorded.amount !== "string" || !unsignedMoney.test(recorded.amount) || BigInt(recorded.amount) === 0n ||
        !["Cash", "BankTransfer"].includes(recorded.method) || !/^\d{4}-\d{2}-\d{2}T/.test(recorded.receivedAt ?? "") ||
        (expected.amount && BigInt(recorded.amount) !== BigInt(expected.amount)) ||
        (expected.paymentMethod && recorded.method !== expected.paymentMethod))) throw new Error("Incomplete payment acknowledgement");
    if (mode === "check-in" && (recorded !== null || !/^\d{4}-\d{2}-\d{2}T/.test(result.checkedInAt ?? "")))
        throw new Error("Incomplete check-in acknowledgement");
    return result;
}

function node(tag, text) {
    const result = document.createElement(tag);
    if (text !== undefined) result.textContent = text;
    return result;
}

function button(label, action) {
    const control = node("button", label);
    control.type = "button";
    control.addEventListener("click", action);
    return control;
}

function field(container, labelText, input) {
    const label = node("label", labelText);
    label.append(input);
    container.append(label);
    return input;
}

function getReference() {
    try {
        const stored = JSON.parse(sessionStorage.getItem(storageKey));
        return Number.isInteger(stored?.id) && stored.id > 0 && /^[a-f0-9]{32}$/.test(stored.key) ? stored : null;
    } catch { return null; }
}

function saveReference(reference) {
    try {
        if (reference) sessionStorage.setItem(storageKey, JSON.stringify(reference));
        else sessionStorage.removeItem(storageKey);
    } catch { /* The same-key retry still works in the current page. */ }
}

export function mountBookingLifecycle(root, dialog, { refresh, denied }) {
    const token = root.querySelector("[data-lifecycle-token]")?.content.querySelector("input")?.value;
    let active;
    let draft;
    let busy = false;
    let reference = getReference();
    const pending = () => busy || draft !== undefined;

    function keepDraft(value) {
        draft = value;
        if (draft) window.addEventListener("beforeunload", warnBeforeLeaving);
        else window.removeEventListener("beforeunload", warnBeforeLeaving);
    }

    function blockClose(event) {
        if (!pending()) return;
        event.preventDefault();
        if (active) active.message.textContent = "Hãy kiểm tra kết quả yêu cầu đang xử lý trước khi đóng.";
    }

    dialog.addEventListener("cancel", blockClose);
    dialog.addEventListener("submit", event => {
        if (event.target.getAttribute("method") === "dialog") blockClose(event);
    });

    function clear() {
        keepDraft(undefined);
        busy = false;
        active = undefined;
    }

    function setReference(value) {
        reference = value;
        saveReference(reference);
    }

    function render(detail, target) {
        const actions = detail.actions;
        const section = node("section");
        section.className = "booking-lifecycle";
        const remaining = deduction(actions.deposit, BigInt(actions.paid) - BigInt(actions.reservedRefund));
        const maximum = deduction(actions.final, actions.paid);
        const funds = BigInt(actions.paid) - BigInt(actions.reservedRefund);
        section.append(node("p", `Đủ điều kiện tính cọc ${money(funds)} · Còn thiếu cọc ${money(remaining)} · Có thể thu thêm ${money(maximum)}`));
        if (actions.checkedInAt) section.append(node("p", `Đã check-in lúc ${dateTime(actions.checkedInAt)}`));
        if (actions.depositExpired) section.append(node("p", "Đơn đã hết hạn ghi nhận cọc."));

        section.append(node("h3", "Lịch sử thanh toán"));
        if (actions.recentPayments.length === 0) section.append(node("p", "Chưa có khoản thanh toán."));
        else {
            const history = node("ul");
            for (const payment of actions.recentPayments) history.append(node("li", paymentHistoryLine(payment)));
            section.append(history);
            if (actions.hasOlderPayments) section.append(node("p", "Hiển thị 50 mục gần nhất."));
        }

        const message = node("p");
        message.setAttribute("role", "status");
        const editor = node("div");
        active = { id: detail.id, target, editor, message };
        const panel = active;
        section.append(message, editor);
        if (!token) return section;
        if (reference?.id === detail.id) {
            showReceiptRecovery(panel);
            return section;
        }
        if (actions.canRecordDeposit && !reference) editor.append(button("Thu cọc", () => depositForm(panel, detail, remaining, maximum)));
        else if (actions.canRecordDeposit && reference)
            message.textContent = "Tab này còn yêu cầu cọc chưa xác nhận. Hãy mở đơn gốc và đối chiếu lịch sử trước khi ghi thêm.";
        if (actions.canCheckIn) editor.append(button("Check-in", () => confirm(panel, detail, "check-in", {},
            `Xác nhận check-in đơn ${detail.code}?`)));
        return section;
    }

    function depositForm(panel, detail, remaining, maximum) {
        const form = node("form");
        form.className = "booking-lifecycle-fields";
        const amount = field(form, "Số tiền đã nhận (₫)", node("input"));
        amount.inputMode = "numeric";
        amount.maxLength = 18;
        amount.required = true;
        amount.value = String(remaining > maximum ? maximum : remaining);
        const method = field(form, "Phương thức", node("select"));
        for (const [key, label] of [["Cash", "Tiền mặt"], ["BankTransfer", "Chuyển khoản"]]) {
            if (key === "BankTransfer" && !detail.actions.canRecordBankTransfer) continue;
            const option = node("option", label);
            option.value = key;
            method.append(option);
        }
        const transfer = node("fieldset");
        const bin = field(transfer, "BIN tài khoản nhận", node("input"));
        const account = field(transfer, "Số tài khoản nhận thực tế", node("input"));
        bin.inputMode = account.inputMode = "numeric";
        bin.maxLength = 6;
        account.maxLength = 40;
        const evidence = node("fieldset");
        evidence.append(node("p", detail.actions.canBackdate
            ? "Đối chiếu sao kê hoặc lịch sử tài khoản nhận. Chọn giờ thực nhận nếu đã nhận trước giờ ghi sổ."
            : "Đối chiếu sao kê hoặc lịch sử thực nhận. Giao dịch đã nhận trước giờ ghi sổ cần Manager hoặc Admin xử lý."));
        const referenceInput = field(evidence, "Mã tham chiếu đã đối chiếu", node("input"));
        referenceInput.maxLength = 100;
        const verified = node("input");
        verified.type = "checkbox";
        field(evidence, "Tôi đã đối chiếu chứng từ, số tiền, tài khoản, tham chiếu và thời điểm thực nhận.", verified);
        const timestamp = node("input");
        timestamp.type = "datetime-local";
        timestamp.step = "1";
        const reason = node("select");
        if (detail.actions.canBackdate) {
            field(form, "Thời điểm thực nhận khác giờ hiện tại (giờ Việt Nam)", timestamp);
            field(form, "Lý do ghi nhận khác thời điểm", reason);
            for (const [value, text] of [["", "Chọn lý do"], ["DelayedEntry", "Ghi sổ trễ"], ["ReceiptReconciled", "Đối chiếu lại chứng từ"]]) {
                const option = node("option", text);
                option.value = value;
                reason.append(option);
            }
        }
        form.append(transfer, evidence);
        function showEvidence() {
            transfer.hidden = method.value !== "BankTransfer";
            evidence.hidden = transfer.hidden && !timestamp.value;
            reason.disabled = !timestamp.value;
        }
        method.addEventListener("change", showEvidence);
        timestamp.addEventListener("input", showEvidence);
        showEvidence();
        const review = node("button", "Kiểm tra trước khi ghi");
        form.append(review, button("Hủy", () => refresh(panel.target, "")));
        form.addEventListener("submit", event => {
            event.preventDefault();
            if (!validDepositAmount(amount.value, String(maximum))) {
                panel.message.textContent = "Nhập số nguyên VND dương trong giới hạn còn thu.";
                amount.focus();
                return;
            }
            const bank = method.value === "BankTransfer";
            if (!evidence.hidden && (!verified.checked || !referenceInput.value.trim() || (bank && (!bin.value || !account.value)) ||
                (timestamp.value && !reason.value))) {
                panel.message.textContent = "Điền chứng từ và xác nhận đã đối chiếu trước khi ghi nhận.";
                return;
            }
            const data = { amount: amount.value, paymentMethod: method.value };
            if (bank) Object.assign(data, { bankBin: bin.value, accountNumber: account.value });
            if (!evidence.hidden) Object.assign(data, { operatorVerified: "true", referenceCode: referenceInput.value });
            if (timestamp.value) Object.assign(data, { actualReceivedAt: `${timestamp.value.length === 16 ? `${timestamp.value}:00` : timestamp.value}+07:00`,
                backdateReason: reason.value });
            const next = BigInt(data.amount) >= remaining ? "Dự kiến đủ cọc." : "Dự kiến còn thiếu cọc.";
            const accountHint = bank ? ` · BIN ${bin.value}, tài khoản ••••${account.value.replace(/[^0-9]/g, "").slice(-4)}` : "";
            confirm(panel, detail, "deposit", data,
                `Ghi nhận đã nhận ${money(data.amount)} cho đơn ${detail.code} · ${bank ? "Chuyển khoản" : "Tiền mặt"}${accountHint}. ${next}`, form);
        });
        panel.editor.replaceChildren(form);
        amount.focus();
    }

    function confirm(panel, detail, mode, data, description, previous) {
        panel.message.textContent = "";
        const review = node("section");
        review.setAttribute("aria-label", "Xác nhận thao tác");
        review.append(node("p", description), button("Xác nhận", () => {
            if (busy || draft) return;
            const key = bookingKey();
            keepDraft(Object.freeze({ mode, id: detail.id, key, data: Object.freeze({ ...data, rowVersion: detail.actions.rowVersion,
                idempotencyKey: key }) }));
            if (mode === "deposit") setReference({ id: detail.id, key });
            void send(panel, previous);
        }), button("Quay lại", () => {
            if (previous) {
                panel.editor.replaceChildren(previous);
                previous.querySelector("input")?.focus();
            } else refresh(panel.target, "");
        }));
        panel.editor.replaceChildren(review);
        review.querySelector("button:last-child")?.focus();
    }

    async function send(panel, previous) {
        if (busy || !draft) return;
        const frozen = draft;
        busy = true;
        panel.editor.replaceChildren();
        panel.message.textContent = "Đang kiểm tra kết quả…";
        try {
            const path = frozen.mode === "deposit" ? "payments" : "check-in";
            const result = committedLifecycle(await bookingResponse(`/ops/bookings/${frozen.id}/${path}`, {
                data: { ...frozen.data, __RequestVerificationToken: token }
            }), frozen.id, frozen.mode, frozen.data);
            if (frozen.mode === "deposit") setReference(null);
            clear();
            refresh(panel.target, result.payment ? `Đã ghi ${money(result.payment.amount)} · Phiếu #${result.payment.id}.` : "Đã check-in.");
        } catch (error) {
            const outcome = lifecycleOutcome(error);
            if (outcome === "denied") { clear(); denied(error.status); return; }
            if (outcome === "rejected" || outcome === "refresh") {
                if (frozen.mode === "deposit") setReference(null);
                keepDraft(undefined);
                if (outcome === "refresh") {
                    busy = false;
                    refresh(panel.target, error.message);
                }
                else {
                    panel.message.textContent = error.message;
                    if (previous) {
                        panel.editor.replaceChildren(previous);
                        previous.querySelector("input")?.focus();
                    }
                }
                return;
            }
            panel.message.textContent = "Chưa xác định kết quả. Kiểm tra lại cùng yêu cầu. Không thu thêm tiền.";
            panel.editor.replaceChildren(button("Kiểm tra lại cùng yêu cầu", () => void send(panel, previous)));
            panel.editor.firstElementChild.focus();
        } finally { busy = false; }
    }

    function showReceiptRecovery(panel) {
        panel.message.textContent = "Còn yêu cầu cọc trước khi tải lại. Kiểm tra biên nhận và lịch sử trước khi ghi thêm. Không thu thêm tiền.";
        const lookup = button("Kiểm tra biên nhận", async () => {
            const observedReference = reference;
            if (active !== panel || observedReference?.id !== panel.id) return;
            panel.editor.replaceChildren(lookup);
            lookup.disabled = true;
            try {
                const result = await bookingResponse(`/ops/bookings/${panel.id}/payments/receipt`, {
                    data: { idempotencyKey: observedReference.key, __RequestVerificationToken: token }
                });
                if (active !== panel || reference !== observedReference) return;
                if (result.outcome === "missing") {
                    panel.message.textContent = "Chưa thấy biên nhận. Yêu cầu trước vẫn có thể đang xử lý. Hãy đối chiếu ngoài hệ thống và lịch sử đơn.";
                    panel.editor.append(button("Đã đối chiếu, ngừng theo dõi yêu cầu", () => {
                        if (active !== panel || reference !== observedReference || lookup.disabled) return;
                        setReference(null);
                        refresh(panel.target, "Đã ngừng theo dõi. Chỉ ghi thêm nếu đã xác định khoản tiền chưa ghi sổ.");
                    }));
                    return;
                }
                const committed = committedLifecycle(result, panel.id, "deposit");
                setReference(null);
                refresh(panel.target, `Đã tìm thấy phiếu #${committed.payment.id} · ${money(committed.payment.amount)}.`);
            } catch (error) {
                if (active !== panel) return;
                if (lifecycleOutcome(error) === "denied") { clear(); denied(error.status); }
                else panel.message.textContent = "Chưa xác định kết quả. Hãy kiểm tra lại biên nhận.";
            } finally { lookup.disabled = false; }
        });
        panel.editor.append(lookup);
    }

    return { render, clear, pending };
}
