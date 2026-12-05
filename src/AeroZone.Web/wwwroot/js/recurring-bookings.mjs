import { bookingKey, bookingResponse } from "./booking-request.mjs";

export function createPreviewRequest() {
    let active;
    return {
        cancel() {
            active?.abort();
            active = undefined;
        },
        start() {
            active?.abort();
            const request = new AbortController();
            active = request;
            return { signal: request.signal, current: () => active === request };
        }
    };
}

const money = value => new Intl.NumberFormat("vi-VN", { style: "currency", currency: "VND" }).format(value);
const text = (tag, value) => Object.assign(document.createElement(tag), { textContent: value });
const dateText = value => typeof value === "string" ? value.slice(0, 10).split("-").reverse().join("/") : "";
export function bookingTime(start, end) {
    const closing = end.slice(0, 10) !== start.slice(0, 10) && end.slice(11, 16) === "00:00";
    return `${dateText(start)} · ${start.slice(11, 16)}–${closing ? "24:00" : end.slice(11, 16)}`;
}
export function knownRejection(error) {
    return ["BKG_STALE", "BKG_WALKIN_CHANGED", "FIX_INACTIVE", "FIX_DUPLICATE", "FIX_ALL_CONFLICT",
        "BKG_OVERLAP", "BKG_COURT_NOT_FOUND"].includes(error.code) ||
        error.status === 422 && error.code !== "VAL_CSRF";
}
const skipText = code => ({
    BKG_OVERLAP: "Trùng đơn đã đặt", BKG_GAP_30: "Để lại khoảng trống 30 phút",
    BKG_PAST: "Đã qua giờ bắt đầu", BKG_DURATION_MAX: "Vượt thời lượng tối đa"
}[code] ?? code);

function mount(form) {
    const kind = form.dataset.recurringForm;
    const find = name => form.querySelector(`[data-${name}]`);
    const field = name => form.elements.namedItem(name);
    const status = find("recurring-status");
    const results = find("recurring-results");
    const submit = form.querySelector('button[type="submit"]');
    const recover = find("recurring-recover");
    const previewRequest = createPreviewRequest();
    const availabilityRequest = createPreviewRequest();
    const customerRequest = createPreviewRequest();
    const cancellation = kind === "cancel";
    const schedule = form.closest("[data-schedule]");
    const dialog = form.closest("dialog");
    const alternativesList = kind === "walk" ? text("div", "") : null;
    if (alternativesList) {
        alternativesList.className = "actions";
        find("walk-time").after(alternativesList);
    }
    const storageKey = `aerozone:recurring:${form.dataset.receipt}`;
    let pending;
    let sending = false;
    let previewReady = false;
    let cancelledSchedule = false;
    let retryBody;
    let walkBranch;
    try {
        const saved = sessionStorage.getItem(storageKey);
        if (/^[a-z0-9]{32}$/.test(saved ?? "")) pending = saved;
    } catch { /* Storage can be unavailable in private browsing. */ }

    const remember = key => {
        pending = key;
        try {
            if (key) sessionStorage.setItem(storageKey, key);
            else sessionStorage.removeItem(storageKey);
        } catch { /* Keep the key in memory for the current page. */ }
    };
    const invalid = () => {
        previewRequest.cancel();
        previewReady = false;
        updateControls();
    };
    const updateControls = () => {
        for (const node of form.querySelectorAll("input,select,textarea,button")) {
            if (node.type === "hidden") continue;
            if (node === recover) continue;
            node.disabled = sending || Boolean(pending) || cancelledSchedule;
        }
        if (submit) submit.disabled = sending || (pending ? !retryBody : !previewReady);
        if (submit) submit.textContent = pending && retryBody ? "Thử lại cùng yêu cầu" : submit.dataset.originalText;
        recover.hidden = !pending;
        recover.disabled = sending;
    };
    if (submit) submit.dataset.originalText = submit.textContent;
    const payload = names => {
        const data = new URLSearchParams();
        for (const name of ["__RequestVerificationToken", ...names]) {
            const value = field(name)?.value;
            if (value) data.set(name, value);
        }
        return data;
    };
    const slots = kind === "walk" ? ["courtId", "confirmedStart", "end", "customerId", "lookupProof"]
        : ["courtId", "weekday", "startTime", "endTime", "startDate", "customerId", "lookupProof", "name", "phone", "notes"];
    const currentBranch = () => Number(schedule?.querySelector("[data-branch-select]")?.value ?? schedule?.dataset.branch);
    const show = lines => results.replaceChildren(...lines.map(line => text("li", line)));

    function selection(customer) {
        customerRequest.cancel();
        field("customerId").value = customer?.id ?? "";
        field("lookupProof").value = customer?.bookingSelectionProof ?? "";
        field("name").value = customer?.name ?? customer?.maskedName ?? "";
        field("phone").value = customer?.phone ?? "";
        find("customer-selection").textContent = customer ? `Đã chọn ${field("name").value}` : "Khách lẻ";
        find("customer-choices").replaceChildren();
        invalid();
    }
    async function lookup(mode) {
        const query = find("customer-query").value.trim();
        if (query.length < 2 && mode !== "quick") {
            status.textContent = "Nhập tên hoặc số điện thoại.";
            return;
        }
        const request = customerRequest.start();
        const options = { signal: request.signal };
        try {
            if (mode === "search") {
                const choices = await bookingResponse(`/api/customers/search?q=${encodeURIComponent(query)}`, options);
                if (!request.current() || pending) return;
                const list = find("customer-choices");
                list.replaceChildren(...choices.map(customer => {
                    const li = text("li", "");
                    const option = text("button", customer.name);
                    option.type = "button";
                    option.addEventListener("click", () => selection(customer), { once: true });
                    li.append(option);
                    return li;
                }));
                status.textContent = choices.length ? "Chọn một hồ sơ." : "Không tìm thấy hồ sơ.";
            } else {
                const data = payload(mode === "quick" ? ["name", "phone"] : []);
                if (mode === "quick") data.set("branchId", currentBranch());
                else data.set("phone", query);
                const customer = await bookingResponse(mode === "quick" ? "/api/customers/quick-add" : "/api/customers/exact-phone",
                    { ...options, data });
                if (!request.current() || pending) return;
                if (customer.active === false) {
                    status.textContent = "Hồ sơ khách không còn hoạt động.";
                    return;
                }
                selection(customer);
                if (mode === "exact") field("phone").value = query;
                status.textContent = "Đã chọn hồ sơ.";
            }
        } catch (error) {
            if (request.current()) status.textContent = error.message || "Không tra cứu được hồ sơ.";
        }
    }

    function branchAvailability(branch, duration, signal) {
        return bookingResponse(`/ops/bookings/walk-in/availability?branchId=${branch}&durationMinutes=${encodeURIComponent(duration)}`,
            { signal });
    }

    async function availability(preferredCourt) {
        invalid();
        field("confirmedStart").value = "";
        field("end").value = "";
        field("courtId").replaceChildren(text("option", "Đang kiểm tra…"));
        alternativesList.replaceChildren();
        const request = availabilityRequest.start();
        const branch = currentBranch();
        const duration = Number(find("walk-duration").value);
        try {
            const data = await branchAvailability(branch, duration, request.signal);
            if (!request.current() || pending) return;
            walkBranch = branch;
            field("confirmedStart").value = data.times.start;
            field("end").value = data.times.end;
            find("walk-time").textContent = `Hiện tại ${data.now.slice(11, 19)} · ${bookingTime(data.times.start, data.times.end)}`;
            const select = field("courtId");
            select.replaceChildren(new Option("Chọn sân", ""), ...data.courts.map(item => {
                const option = new Option(item.conflict ? `${item.court.name} · ${item.conflict.message}` : item.court.name, item.court.id);
                option.disabled = Boolean(item.conflict);
                return option;
            }));
            if ([...select.options].some(option => option.value === preferredCourt && !option.disabled))
                select.value = preferredCourt;
            status.textContent = data.courts.some(item => !item.conflict) ? "Chọn sân để xem giá." : "Không có sân phù hợp với thời lượng đã chọn.";
            const gapCourts = new Set(data.courts.filter(item => item.conflict?.code === "BKG_GAP_30").map(item => item.court.id));
            if (gapCourts.size === 0) return;
            const alternatives = await Promise.allSettled([duration - 30, duration + 30].filter(value => value >= 60 && value <= 1080)
                .map(async value => ({ duration: value, data: await branchAvailability(branch, value, request.signal) })));
            if (!request.current() || pending || currentBranch() !== branch) return;
            for (const result of alternatives) {
                if (result.status !== "fulfilled" || result.value.data.times.start !== data.times.start) continue;
                for (const item of result.value.data.courts.filter(item => gapCourts.has(item.court.id) && !item.conflict)) {
                    const choice = text("button", `${item.court.name} · ${result.value.duration} phút`);
                    choice.type = "button";
                    choice.className = "quiet";
                    choice.addEventListener("click", () => {
                        find("walk-duration").value = result.value.duration;
                        void availability(String(item.court.id));
                    });
                    alternativesList.append(choice);
                }
            }
        } catch (error) {
            if (request.current()) status.textContent = error.message || "Không kiểm tra được sân.";
        }
    }

    async function preview() {
        invalid();
        if (pending || sending) return;
        const request = previewRequest.start();
        status.textContent = "Đang kiểm tra…";
        try {
            if (kind === "walk" && (walkBranch !== currentBranch() || !field("confirmedStart").value)) {
                status.textContent = "Kiểm tra sân trống trước khi xem giá.";
                return;
            }
            const data = await bookingResponse(form.dataset.preview, cancellation ? { signal: request.signal }
                : { signal: request.signal, data: payload(slots) });
            if (!request.current() || pending) return;
            if (cancellation) {
                field("rowVersion").value = data.version;
                field("confirmation").value = data.confirmation;
                show(data.weeks.map(week => week.eligible
                    ? `${week.code} · Hạn hủy miễn phí ${dateText(week.freeUntil)} ${week.freeUntil.slice(11, 16)} · Đã trả ${money(week.amounts.paid)} · Đang chờ hoàn ${money(week.amounts.reserved)} · Giữ ${money(week.amounts.policyRetention)} · Hoàn thêm ${money(week.amounts.newRefund)}`
                    : `${week.code} · Giữ nguyên`));
                const eligible = data.weeks.filter(week => week.eligible);
                const total = key => money(eligible.reduce((sum, week) => sum + week.amounts[key], 0));
                status.textContent = `${eligible.length} đơn đủ điều kiện hủy. Đã trả ${total("paid")} · Hoàn đang mở ${total("reserved")} · Giữ ${total("policyRetention")} · Hoàn mới ${total("newRefund")}.`;
                previewReady = data.schedule.isActive;
            } else if (kind === "fixed") {
                show(data.weeks.map(week => `${bookingTime(week.times.start, week.times.end)} · ${week.skip?.message ?? `${money(week.price)} · Cọc ${money(week.deposit)}`}`));
                previewReady = data.weeks.length === 4 && data.weeks.some(week => !week.skip);
                status.textContent = previewReady ? "Kiểm tra kết quả từng tuần rồi xác nhận." : "Cả bốn tuần đều không thể đặt sân.";
            } else {
                show([`${bookingTime(data.start, data.end)} · ${money(data.finalAmount)} · Giảm ${data.discountPercent}% · Cọc 0 ₫`]);
                previewReady = true;
                status.textContent = "Xác nhận để ghi nhận khách đã vào sân.";
            }
            updateControls();
        } catch (error) {
            if (request.current()) status.textContent = error.message || "Chưa xem trước được.";
        }
    }

    function renderResult(data) {
        if (kind === "walk") {
            const snapshot = data.snapshot;
            if (!Number.isInteger(data.id) || !snapshot?.quote?.times?.start || !snapshot?.court?.branchId)
                throw new Error("Chưa xác nhận được booking.");
            status.textContent = `Đã nhận sân · ${data.code}`;
            const notice = schedule.querySelector("[data-booking-notice]");
            notice.textContent = status.textContent;
            notice.hidden = false;
            dialog?.close();
            const day = snapshot.quote.times.start.slice(0, 10);
            const date = schedule.querySelector("[data-schedule-date]");
            const branch = schedule.querySelector("[data-branch-select]");
            if (branch) branch.value = String(snapshot.court.branchId);
            date.value = day;
            date.dispatchEvent(new Event("change"));
            schedule.dispatchEvent(new CustomEvent("aerozone:schedule-booking-saved", { detail: {
                id: data.id, branchId: snapshot.court.branchId, date: day, notice: status.textContent
            } }));
        } else {
            if (!Number.isInteger(data.scheduleId) || !Array.isArray(data.weeks)) throw new Error("Chưa xác nhận được kết quả.");
            if (cancellation) {
                cancelledSchedule = true;
                const summary = form.closest(".panel")?.querySelector("h2 + p");
                if (summary) summary.textContent = summary.textContent.replace(/Đang hoạt động$/, "Đã hủy lịch");
                show(data.weeks.map(week => `Đơn #${week.bookingId} · ${week.cancelled ? "Đã hủy" : "Giữ nguyên"}`));
                for (const week of data.weeks.filter(item => Number.isInteger(item.refundId))) {
                    const item = text("li", "");
                    const link = text("a", `Yêu cầu hoàn #${week.refundId}`);
                    link.href = `/ops/refunds/${week.refundId}`;
                    item.append(link);
                    results.append(item);
                }
                status.textContent = `Đã ngừng lịch. Đã hủy ${data.cancelledCount} đơn.`;
            } else {
                if (data.weeks.length !== 4) throw new Error("Kết quả chưa đủ bốn tuần.");
                show(data.weeks.map(week => `${dateText(week.date)} · ${week.bookingCode ?? skipText(week.skipCode)}`));
                status.textContent = "Đã lưu lịch cố định.";
                const link = text("a", "Xem lịch vừa tạo");
                link.href = `/ops/fixed-schedules/${data.scheduleId}`;
                const row = text("li", "");
                row.append(link);
                results.append(row);
            }
        }
    }

    async function send(recovery) {
        if (sending || recovery && !pending || !recovery && !pending && !previewReady) return;
        if (!recovery && !pending) {
            retryBody = payload(cancellation ? ["rowVersion", "confirmation", "reason"] : [...new Set([...slots, "name", "phone", "notes"])]);
            remember(bookingKey());
            retryBody.set("requestKey", pending);
        }
        const key = pending;
        if (!recovery && !retryBody) return;
        sending = true;
        updateControls();
        try {
            const data = recovery
                ? await bookingResponse(form.dataset.receipt, {}, (url, options) => fetch(url, {
                    ...options, headers: { ...options.headers, "Idempotency-Key": key }
                }))
                : await bookingResponse(form.action, { data: retryBody });
            if (pending !== key) return;
            renderResult(data);
            remember(undefined);
            retryBody = undefined;
            previewReady = false;
        } catch (error) {
            if (pending !== key) return;
            if (!recovery && knownRejection(error)) {
                remember(undefined);
                retryBody = undefined;
                invalid();
            }
            status.textContent = error.status && error.message ? error.message
                : "Chưa xác định kết quả. Giữ khóa và kiểm tra biên nhận.";
        } finally {
            sending = false;
            updateControls();
        }
    }

    form.addEventListener("input", event => {
        if (event.target === find("walk-duration")) {
            availabilityRequest.cancel();
            field("confirmedStart").value = "";
            field("end").value = "";
        }
        invalid();
    });
    form.addEventListener("submit", event => { event.preventDefault(); void send(false); });
    find("recurring-preview")?.addEventListener("click", preview);
    recover.addEventListener("click", () => void send(true));
    find("customer-find")?.addEventListener("click", () => void lookup("search"));
    find("customer-exact")?.addEventListener("click", () => void lookup("exact"));
    find("walk-quick-add")?.addEventListener("click", () => void lookup("quick"));
    find("walk-anonymous")?.addEventListener("click", () => selection(null));
    find("walk-availability")?.addEventListener("click", availability);
    const open = schedule?.querySelector("[data-walk-in-open]");
    open?.addEventListener("click", () => {
        dialog.showModal();
        if (!pending) void availability();
    });
    dialog?.addEventListener("close", () => open?.focus());
    if (kind === "walk") selection(null);
    if (pending) status.textContent = "Còn yêu cầu chưa xác định. Hãy kiểm tra biên nhận.";
    updateControls();
    form.dataset.recurringReady = "true";
}

if (typeof document !== "undefined") document.querySelectorAll("[data-recurring-form]").forEach(mount);
