const opening = 360;
const closing = 1440;
const step = 30;
const maxRows = (closing - opening) / step;
const whole = (text, min, max) => {
    if (typeof text !== "string" || !/^(0|[1-9][0-9]{0,8})$/.test(text) || /[^0-9]/.test(text)) return null;
    const value = Number(text);
    return value >= min && value <= max ? value : null;
};

export function checkCoverage(day, rules) {
    const issues = [];
    const format = (message, row = null, field = null) => ({ code: "VAL_FORMAT", message, row, field });
    const interval = (isGap, startMinute, endMinute) => ({
        code: isGap ? "PRC_NOT_COVERED" : "PRC_OVERLAP", message: isGap ? "Thiếu khung giá" : "Các khung giá bị chồng lấn",
        startMinute, endMinute
    });
    if (day !== "Weekday" && day !== "Weekend")
        return { valid: false, issues: [format("Loại ngày không hợp lệ.", null, "dayType")] };
    if (rules.length === 0)
        return { valid: false, issues: [{ code: "VAL_REQUIRED", message: "Thêm ít nhất một khung giá." }, interval(true, opening, closing)] };
    if (rules.length > maxRows)
        return { valid: false, issues: [format("Mỗi bộ giá có tối đa 36 khung.")] };

    const bands = [];
    rules.forEach((rule, row) => {
        const priorCount = issues.length;
        const start = whole(rule.startMinute, opening, closing - step);
        const end = whole(rule.endMinute, opening + step, closing);
        const startOk = start !== null && start % step === 0;
        const endOk = end !== null && end % step === 0;
        if (rule.dayType !== day)
            issues.push(format("Khung giá phải thuộc loại ngày đang chọn.", row, "dayType"));
        if (!startOk)
            issues.push(format("Giờ bắt đầu phải nằm trong các mốc từ 06:00 đến 23:30.", row, "startMinute"));
        if (!endOk || (startOk && start >= end))
            issues.push(format("Giờ kết thúc phải sau giờ bắt đầu và nằm trong các mốc đến 24:00.", row, "endMinute"));
        if (whole(rule.pricePerHour, 0, 100_000_000) === null)
            issues.push(format("Giá phải là số nguyên từ 0 đến 100.000.000 ₫.", row, "pricePerHour"));
        if (priorCount === issues.length) bands.push({ start, end });
    });
    if (issues.length > 0) return { valid: false, issues };
    const slots = Array(maxRows).fill(0);
    for (const { start, end } of bands)
        for (let minute = start; minute < end; minute += step)
            slots[(minute - opening) / step]++;
    for (let slot = 0; slot < maxRows;) {
        const category = Math.min(slots[slot], 2);
        const first = slot++;
        while (slot < maxRows && Math.min(slots[slot], 2) === category) slot++;
        if (category !== 1) issues.push(interval(category === 0, opening + first * step, opening + slot * step));
    }
    return { valid: issues.length === 0, issues };
}

function initEditor(form) {
    const rows = form.querySelector("[data-price-rows]");
    const add = form.querySelector("[data-price-add]");
    const save = form.querySelector("[data-price-save]");
    const state = form.querySelector("[data-price-state]");
    const issues = form.querySelector("[data-price-issues]");
    const template = document.querySelector("[data-price-template]");
    const discard = document.querySelector("[data-price-discard]");
    const day = form.elements.namedItem("day").value;
    const draft = () => [...rows.querySelectorAll("[data-price-row]")].map(row => ({
        dayType: row.querySelector("[name=rowDayType]").value,
        startMinute: row.querySelector("[name=startMinute]").value,
        endMinute: row.querySelector("[name=endMinute]").value,
        pricePerHour: row.querySelector("[name=pricePerHour]").value
    }));
    const original = JSON.stringify(draft());
    const hhmm = minute => [Math.floor(minute / 60), minute % 60].map(part => String(part).padStart(2, "0")).join(":");
    let nextUrl;
    function render() {
        const current = draft();
        const coverage = checkCoverage(day, current);
        state.textContent = coverage.valid ? "Hợp lệ · Phủ kín 06:00–24:00" : "Bộ giá chưa hợp lệ";
        state.classList.toggle("error", !coverage.valid);
        save.disabled = !coverage.valid;
        add.disabled = current.length >= maxRows;
        rows.querySelectorAll('[aria-invalid="true"]').forEach(control => control.removeAttribute("aria-invalid"));
        issues.replaceChildren(...coverage.issues.map(issue => {
            const entry = document.createElement("li");
            const prefix = issue.row == null ? "" : `Khung ${issue.row + 1} · `;
            const suffix = issue.startMinute == null ? "" : ` ${hhmm(issue.startMinute)}–${hhmm(issue.endMinute)}`;
            entry.textContent = prefix + issue.message + suffix;
            const control = issue.row == null ? null : rows.children[issue.row]?.querySelector(`[name="${issue.field}"]`);
            control?.setAttribute("aria-invalid", "true");
            return entry;
        }));
        return coverage.valid;
    }
    form.addEventListener("input", render);
    form.addEventListener("change", render);
    rows.addEventListener("click", event => {
        const row = event.target.closest("[data-price-remove]")?.closest("[data-price-row]");
        if (!row) return;
        const neighbor = row.nextElementSibling ?? row.previousElementSibling;
        row.remove();
        render();
        (neighbor?.querySelector("[data-price-remove]") ?? add).focus();
    });
    add.addEventListener("click", () => {
        if (rows.children.length >= maxRows) return;
        rows.append(template.content.cloneNode(true));
        render();
        rows.lastElementChild.querySelector("select").focus();
    });
    form.addEventListener("submit", event => {
        if (!render()) {
            event.preventDefault();
            event.stopPropagation();
        }
    });
    document.querySelectorAll("[data-price-leave]").forEach(link => link.addEventListener("click", event => {
        if (form.dataset.priceUnsaved !== "true" && JSON.stringify(draft()) === original) return;
        event.preventDefault();
        nextUrl = link.href;
        discard.returnValue = "stay";
        discard.showModal();
    }));
    discard.addEventListener("close", () => {
        if (discard.returnValue === "leave" && nextUrl) window.location.assign(nextUrl);
        nextUrl = null;
    });
    render();
}

if (typeof document !== "undefined") {
    const priceEditor = document.querySelector("[data-price-editor]");
    if (priceEditor) initEditor(priceEditor);
}
