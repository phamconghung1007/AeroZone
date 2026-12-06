import {
    SLOT_COUNT, buildColumns, createLatestRequest, displayDate, formatMoney, isPastSlot,
    nextTarget, paymentLabelKey, requestJson, shiftDate, slotTime, vietnamDate
} from "./schedule-rules.mjs";
import { formatLifecycleMoney, mountBookingLifecycle } from "./booking-lifecycle.mjs";
import { mountFinancialActions } from "./financial-actions.mjs";

const errors = {
    400: "InvalidQuery", 401: "LoginRequired", 403: "ScopeDenied",
    404: "Missing", 409: "Inconsistent", 422: "InvalidQuery"
};
const element = (tag, className, text) => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
};
const formatLocal = value => value ? `${slotTimeLabel(value)} · ${displayDate(value.slice(0, 10))}` : "—";
const slotTimeLabel = value => value.slice(11, 16);

export function mountSchedule(root) {
    if (!root?.dataset.branch) return;
    const labels = JSON.parse(root.dataset.scheduleLabels);
    const errorText = error => labels[errors[error?.status] ?? "RequestFailed"];
    const find = name => root.querySelector(`[data-${name}]`);
    const select = find("branch-select");
    const dateInput = find("schedule-date");
    const dateDisplay = find("date-display");
    const caption = find("schedule-caption");
    const message = find("schedule-message");
    const error = find("schedule-error");
    const login = find("schedule-login");
    const refresh = find("schedule-refresh");
    const scroll = find("schedule-scroll");
    const grid = find("schedule-grid");
    const dialog = find("schedule-panel");
    const panelTitle = find("panel-title");
    const panelBody = find("panel-body");
    const scheduleRequest = createLatestRequest();
    const panelRequest = createLatestRequest();
    const dateButtons = [...root.querySelectorAll("[data-date-step]")];
    let date = dateInput.value;
    let today = root.dataset.today;
    let cells = [];
    let emptySlots = [];
    let focused;
    let opener;
    let clock;
    let clockTimer;
    let recentBooking;
    const lifecycle = mountBookingLifecycle(root, dialog, {
        refresh: (target, notice) => {
            const status = find("booking-notice");
            status.textContent = notice;
            status.hidden = !notice;
            root.dispatchEvent(new CustomEvent("aerozone:schedule-booking-saved", {
                detail: { ...target, notice }
            }));
        },
        denied: status => root.dispatchEvent(new CustomEvent("aerozone:booking-denied", { detail: status }))
    });

    const isPast = slot => isPastSlot(date, slot, clock.serverTime, performance.now() - clock.arrival);
    const currentDate = () => clock ? vietnamDate(clock.serverTime, performance.now() - clock.arrival) : today;

    function updateFocus(target, move = false) {
        if (focused) focused.button.tabIndex = -1;
        focused = target;
        if (!target) return;
        target.button.tabIndex = 0;
        if (move) target.button.focus();
    }

    const firstTarget = () => cells.flat().find(Boolean);

    function markPast() {
        emptySlots = emptySlots.filter(target => {
            if (!isPast(target.row)) return true;
            const hadFocus = document.activeElement === target.button;
            target.button.replaceWith(position(element("div", "schedule-slot schedule-past"), target.col, target.row));
            cells[target.col][target.row] = null;
            if (focused === target) {
                updateFocus(firstTarget(), hadFocus);
                if (hadFocus && !focused) refresh.focus();
            }
            return false;
        });
    }

    function position(node, col, row, span = 1) {
        node.style.gridColumnStart = String(col + 2);
        node.style.gridRow = `${row + 2} / span ${span}`;
        return node;
    }

    function render(schedule, columns, restoreFocus) {
        clock = { serverTime: Date.parse(schedule.serverNow), arrival: performance.now() };
        today = schedule.serverNow.slice(0, 10);
        message.textContent = columns.length ? "" : labels.NoCourts;
        if (!columns.length) return;
        grid.style.setProperty("--schedule-courts", String(columns.length));
        const fragment = document.createDocumentFragment();
        fragment.append(position(element("div", "schedule-head schedule-corner", labels.Time), -1, -1));
        for (let row = 0; row <= SLOT_COUNT; row++) {
            fragment.append(position(element("div", row === SLOT_COUNT ? "schedule-time schedule-closing" : "schedule-time",
                slotTime(row)), -1, row));
        }

        for (const [col, { court, slots }] of columns.entries()) {
            cells[col] = Array(SLOT_COUNT).fill(null);
            const heading = element("div", "schedule-head", court.name);
            heading.append(element("small", "", court.type === "VIP" ? labels.VIP : labels.Standard));
            fragment.append(position(heading, col, -1));
            for (const [row, booking] of slots.entries()) {
                if (booking && row !== booking.startSlot) continue;
                if (!booking && isPast(row)) {
                    fragment.append(position(element("div", "schedule-slot schedule-past"), col, row));
                    continue;
                }
                const span = booking?.spanSlots ?? 1;
                const button = element("button", booking ? `schedule-booking status-${booking.status}` : "schedule-slot");
                button.type = "button";
                button.tabIndex = -1;
                const target = { col, row, span, court, booking, button };
                if (booking) {
                    if (recentBooking?.id === booking.id) {
                        button.classList.add("schedule-recent-booking");
                        if (dialog.open) opener = button;
                    }
                    const fields = [booking.code, booking.customer, booking.phone || "—",
                        labels[booking.status], labels[paymentLabelKey(booking)]];
                    button.append(element("strong", "", fields[0]), ...fields.slice(1).map(value => element("span", "", value)));
                    button.setAttribute("aria-label", `${court.name}, ${slotTime(row)}–${slotTime(row + span)}, ${fields.join(", ")}`);
                } else {
                    emptySlots.push(target);
                    button.setAttribute("aria-label", `${court.name}, ${slotTime(row)}, ${labels.EmptySlot}`);
                }
                for (let i = row; i < row + span; i++) cells[col][i] = target;
                fragment.append(position(button, col, row, span));
                button.addEventListener("focus", () => updateFocus(target));
                button.addEventListener("click", () => activate(target));
                button.addEventListener("keydown", event => {
                    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(event.key)) return;
                    event.preventDefault();
                    markPast();
                    const next = nextTarget(cells, target, event.key);
                    if (next) updateFocus(next, true);
                });
            }
        }
        grid.replaceChildren(fragment);
        scroll.hidden = false;
        updateFocus(firstTarget(), restoreFocus && document.activeElement === refresh);
        clearInterval(clockTimer);
        clockTimer = setInterval(markPast, 1000);
    }

    function clearGrid() {
        clearInterval(clockTimer);
        cells = [];
        emptySlots = [];
        focused = undefined;
        grid.replaceChildren();
        scroll.hidden = true;
        scroll.setAttribute("aria-busy", "false");
    }

    function reset() {
        lifecycle.clear();
        clearGrid();
        panelRequest.cancel();
        if (dialog.open) dialog.close();
        opener = undefined;
        panelTitle.textContent = labels.Detail;
        panelBody.replaceChildren();
        error.hidden = true;
        login.hidden = true;
    }

    function refreshSchedule(preservePanel = false) {
        const background = preservePanel === true;
        if (!background && lifecycle.pending()) return;
        const formOpen = dialog.open && dialog.classList.contains("counter-booking");
        const restoreFocus = !formOpen && (grid.contains(document.activeElement) || !background && dialog.open);
        if (restoreFocus) refresh.focus();
        if (background) {
            error.hidden = true;
            login.hidden = true;
        } else if (formOpen) {
            clearGrid();
            error.hidden = true;
            login.hidden = true;
        } else reset();
        const branchId = Number(select?.value ?? root.dataset.branch);
        const requestDate = date;
        dateInput.value = requestDate;
        dateDisplay.textContent = displayDate(requestDate);
        caption.textContent = `${labels.DayCaption} ${displayDate(requestDate)}`;
        for (const button of dateButtons) button.disabled = !shiftDate(date, Number(button.dataset.dateStep));
        message.textContent = labels.Loading;
        scroll.setAttribute("aria-busy", "true");
        const query = new URLSearchParams({ branchId, date: requestDate });
        void scheduleRequest.run(
            async signal => {
                const result = await requestJson(`/api/schedule?${query}`, signal);
                return { result, columns: buildColumns(result, branchId, requestDate) };
            },
            ({ result, columns }) => {
                scroll.setAttribute("aria-busy", "false");
                render(result, columns, restoreFocus);
            },
            problem => {
                if (problem?.status === 401 || problem?.status === 403) {
                    reset();
                    root.dispatchEvent(new CustomEvent("aerozone:schedule-denied", { detail: problem.status }));
                } else if (background && problem?.status === 404) clearGrid();
                scroll.setAttribute("aria-busy", "false");
                message.textContent = "";
                error.hidden = false;
                error.textContent = errorText(problem);
                login.hidden = problem?.status !== 401;
            });
    }

    function description(fields) {
        const list = element("dl");
        for (const [label, value] of fields) list.append(element("dt", "", label), element("dd", "", value));
        return list;
    }

    function activate(target) {
        if (lifecycle.pending()) return;
        if (!target.booking && isPast(target.row)) {
            markPast();
            return;
        }
        panelRequest.cancel();
        opener = target.button;
        if (target.booking) {
            const saved = target.saved ? element("p", "", target.saved) : null;
            const showDetail = content => panelBody.replaceChildren(...(saved ? [saved, content] : [content]));
            panelTitle.textContent = labels.Detail;
            showDetail(element("p", "", labels.LoadingDetail));
            if (!dialog.open) dialog.showModal();
            void panelRequest.run(signal => requestJson(`/ops/bookings/${target.booking.id}/panel`, signal), detail => {
                panelTitle.textContent = detail.code;
                const content = element("div");
                content.append(description([
                    [labels.Branch, detail.branch], [labels.Court, detail.court], [labels.Start, formatLocal(detail.start)],
                    [labels.End, formatLocal(detail.end)], [labels.Type, labels[detail.type] ?? "—"],
                    [labels.Channel, labels[detail.channel] ?? "—"], [labels.Contact, detail.customer],
                    [labels.Phone, detail.phone || "—"], [labels.Status, labels[detail.status] ?? "—"],
                    [labels.Original, formatLifecycleMoney(detail.actions.original)], [labels.Discount, `${detail.discount.toLocaleString("vi-VN")}%`],
                    [labels.Final, formatLifecycleMoney(detail.actions.final)], [labels.Deposit, formatLifecycleMoney(detail.actions.deposit)],
                    [labels.Paid, formatLifecycleMoney(detail.actions.paid)], [labels.Refund, formatLifecycleMoney(detail.actions.reservedRefund)],
                    [labels.Payment, labels[paymentLabelKey(detail)]],
                    [labels.Difference, formatLifecycleMoney(BigInt(detail.actions.final) - BigInt(detail.actions.paid))],
                    [labels.DepositDeadline, formatLocal(detail.depositDeadline)]
                ]));
                content.append(lifecycle.render(detail, { id: detail.id, branchId: Number(select?.value ?? root.dataset.branch), date }));
                content.append(financialLinks(detail, target));
                showDetail(content);
            }, problem => {
                showDetail(element("p", "schedule-error", errorText(problem)));
                if (problem?.status === 401 || problem?.status === 403) {
                    saved?.remove();
                    const notice = find("booking-notice");
                    notice.textContent = "";
                    notice.hidden = true;
                    scheduleRequest.cancel();
                    clearGrid();
                    message.textContent = "";
                    error.textContent = errorText(problem);
                    error.hidden = false;
                }
                if (problem?.status === 401) {
                    login.hidden = false;
                    const link = element("a", "", labels.SignIn);
                    link.href = login.getAttribute("href");
                    panelBody.append(link);
                }
            });
        } else {
            /** @type {{branchId: number, courtId: number, date: string, slotIndex: number, start: string}} */
            const selection = Object.freeze({
                branchId: Number(select?.value ?? root.dataset.branch), courtId: target.court.id, date,
                slotIndex: target.row, start: `${date}T${slotTime(target.row)}:00`
            });
            root.dispatchEvent(new CustomEvent("aerozone:schedule-select", { bubbles: true, detail: selection }));
        }
    }

    function financialLinks(detail, target) {
        const controls = element("div", "actions");
        const invoice = element("a", "", "Phiếu thanh toán");
        invoice.href = `/ops/invoices/${detail.id}`;
        const refunds = element("a", "", "Yêu cầu hoàn tiền");
        refunds.href = `/ops/bookings/${detail.id}/refunds/request`;
        controls.append(invoice);
        if (detail.status !== "Completed" || root.dataset.canRequestCompleted === "true") controls.append(refunds);
        if (!["Pending", "Confirmed"].includes(detail.status) ||
            Date.parse(`${detail.start}+07:00`) <= Date.parse(detail.actions.serverNow))
            return controls;
        const cancel = element("button", "quiet", "Hủy đơn");
        cancel.type = "button";
        controls.append(cancel);
        cancel.addEventListener("click", () => {
            if (lifecycle.pending()) return;
            const path = `/ops/bookings/${detail.id}/cancel`;
            void panelRequest.run(signal => requestJson(path, signal), quote => {
                const section = element("section");
                const back = element("button", "quiet", "Về chi tiết đơn");
                back.type = "button";
                back.addEventListener("click", () => activate(target));
                section.append(element("h3", "", `Hủy đơn ${quote.bookingCode}`), description([
                    ["Bắt đầu", formatLocal(quote.start)], ["Miễn phí hủy đến", formatLocal(quote.freeUntil)],
                    ["Tiền thực còn trong sổ", formatLifecycleMoney(quote.paid)],
                    ["Đang chờ hoàn", formatLifecycleMoney(quote.reserved)],
                    ["Giữ lại theo chính sách", formatLifecycleMoney(quote.retention)],
                    ["Yêu cầu hoàn mới", formatLifecycleMoney(quote.newRefund)],
                    ["Còn lại sau các nghĩa vụ hoàn", formatLifecycleMoney(quote.remaining)]
                ]));
                if (quote.eligible) {
                    section.append(element("p", "", "Yêu cầu hoàn phát sinh sẽ chờ xử lý."));
                    const form = root.querySelector("[data-cancel-template]").content.firstElementChild.cloneNode(true);
                    form.action = path;
                    form.dataset.recoveryScope = `cancel-${detail.id}`;
                    for (const name of ["rowVersion", "paid", "reserved", "retention", "newRefund"])
                        form.elements.namedItem(name).value = quote[name];
                    section.append(form);
                    const selectedBranch = Number(select?.value ?? root.dataset.branch);
                    const selectedDate = date;
                    mountFinancialActions(section, receipt => {
                        if (selectedBranch === Number(select?.value ?? root.dataset.branch) && selectedDate === date)
                            root.dispatchEvent(new CustomEvent("aerozone:cancelled", { detail: receipt }));
                    });
                } else {
                    section.append(element("p", "", "Đơn hiện không thể hủy."));
                }
                section.append(back);
                panelBody.replaceChildren(section);
                back.focus();
            }, problem => controls.append(element("p", "schedule-error", errorText(problem))));
        });
        return controls;
    }

    function changeDate(newDate) {
        if (lifecycle.pending()) {
            dateInput.value = date;
            return;
        }
        if (newDate && newDate !== date) {
            date = newDate;
            refreshSchedule();
        }
    }

    select?.addEventListener("change", refreshSchedule);
    dateInput.addEventListener("change", () => {
        const picked = shiftDate(dateInput.value, 0);
        if (!picked) dateInput.value = date;
        else changeDate(picked);
    });
    for (const button of dateButtons) button.addEventListener("click", () => changeDate(shiftDate(date, Number(button.dataset.dateStep))));
    find("schedule-today").addEventListener("click", () => changeDate(currentDate()));
    refresh.addEventListener("click", refreshSchedule);
    root.addEventListener("aerozone:schedule-invalidate", refreshSchedule);
    root.addEventListener("aerozone:schedule-live-refresh", () => refreshSchedule(true));
    root.addEventListener("aerozone:cancelled", event => {
        const notice = find("booking-notice");
        notice.textContent = event.detail.refundId ? "Đã hủy đơn. Yêu cầu hoàn đang chờ duyệt." : "Đã hủy đơn.";
        notice.hidden = false;
        if (event.detail.refundId) {
            const link = element("a", "", " Xem yêu cầu hoàn tiền");
            link.href = `/ops/refunds/${event.detail.refundId}`;
            notice.append(link);
        }
        dialog.close();
        root.dispatchEvent(new CustomEvent("aerozone:schedule-invalidate"));
    });
    root.addEventListener("aerozone:schedule-booking-saved", event => {
        const { id, branchId, date: day, notice } = event.detail;
        if (branchId !== Number(select?.value ?? root.dataset.branch) || day !== date) return;
        recentBooking = { id };
        root.dispatchEvent(new CustomEvent("aerozone:schedule-invalidate"));
        activate({ booking: { id }, button: refresh, saved: notice });
    });
    root.addEventListener("aerozone:booking-denied", event => {
        scheduleRequest.cancel();
        reset();
        message.textContent = "";
        error.textContent = errorText({ status: event.detail });
        error.hidden = false;
        login.hidden = event.detail !== 401;
    });
    dialog.addEventListener("close", () => {
        if (dialog.open) return;
        lifecycle.clear();
        panelRequest.cancel();
        panelTitle.textContent = labels.Detail;
        panelBody.replaceChildren();
        if (opener?.isConnected) opener.focus();
        else if (!document.activeElement?.matches("button, select, input, a")) refresh.focus();
        opener = undefined;
    });
    document.addEventListener("keydown", event => {
        if (dialog.open || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey ||
            event.target instanceof Element && event.target.closest("input, select, button, textarea, a, [contenteditable]")) return;
        if (event.key === "ArrowLeft" || event.key === "ArrowRight") {
            event.preventDefault();
            changeDate(shiftDate(date, event.key === "ArrowLeft" ? -1 : 1));
        } else if (event.key.toLowerCase() === "t") changeDate(currentDate());
    });
    window.addEventListener("pagehide", () => {
        scheduleRequest.cancel();
        reset();
    });
    window.addEventListener("pageshow", event => {
        if (event.persisted) refreshSchedule();
    });
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden) refreshSchedule();
    });
    refreshSchedule();
}

if (typeof document !== "undefined") mountSchedule(document.querySelector("[data-schedule]"));
