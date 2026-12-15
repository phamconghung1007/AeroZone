export function selectInterval(previous, court, index, slots) {
    if (slots[index] !== "free") return previous;
    const anchor = previous?.court === court ? previous.anchor : index;
    const first = Math.min(anchor, index), last = Math.max(anchor, index);
    if (slots.slice(first, last + 1).some(x => x !== "free")) return null;
    return { court, anchor, first, last };
}

const time = i => String(6 + Math.floor(i / 2)).padStart(2, "0") + (i % 2 ? ":30" : ":00");
const vnd = new Intl.NumberFormat("vi-VN", { style: "currency", currency: "VND" });

function mount() {
    const el = id => document.getElementById(id);
    const branch = el("branch"), date = el("date"), courts = el("courts"), next = el("next");
    const status = el("status"), price = el("price"), selection = el("selection"), retry = el("retry");
    let generation = 0, timer, request, rows = [], selected, revision;
    const reset = () => {
        generation++; clearTimeout(timer); request?.abort(); request = new AbortController();
        next.disabled = true; revision = null; price.textContent = "";
        return generation;
    };
    async function read(url, body) {
        const options = { signal: request.signal, redirect: "manual", cache: "no-store" };
        if (body) {
            body.__RequestVerificationToken = document.querySelector("[name=__RequestVerificationToken]").value;
            Object.assign(options, { method: "POST", body: new URLSearchParams(body) });
        }
        const response = await fetch(url, options);
        if (response.type === "opaqueredirect" || response.status === 401 || response.status === 403) {
            reset(); rows = []; selected = null; courts.replaceChildren(); selection.textContent = "";
            branch.replaceChildren(); branch.disabled = date.disabled = true; retry.hidden = true;
            status.textContent = "Phiên đăng nhập không còn hợp lệ. Vui lòng đăng nhập lại."; return null;
        }
        if (!response.ok) {
            const problem = await response.json().catch(() => ({}));
            throw Object.assign(new Error(problem.detail || "Không thể tải dữ liệu. Hãy thử lại."), { code: problem.code });
        }
        return response.json();
    }
    function fields() {
        return { branchId: branch.value, courtId: selected.court, date: date.value, first: selected.first, last: selected.last };
    }
    function change(candidate, notice) {
        const epoch = reset();
        selected = candidate;
        for (const button of courts.querySelectorAll("button")) {
            const active = candidate && +button.dataset.court === candidate.court && +button.dataset.index >= candidate.first &&
                +button.dataset.index <= candidate.last;
            const pressed = String(Boolean(active));
            if (button.getAttribute("aria-pressed") !== pressed) button.setAttribute("aria-pressed", pressed);
        }
        selection.textContent = "Chưa chọn sân";
        if (!candidate) { status.textContent = "Hãy chọn một dải giờ trống liên tục."; return; }
        const court = rows.find(row => row.id === candidate.court);
        selection.textContent = court.name + " · " + time(candidate.first) + " – " + time(candidate.last + 1) +
            " · " + (candidate.last - candidate.first + 1) * 30 + " phút";
        if (candidate.first === candidate.last) { status.textContent = "Chọn thêm ô liền kề để đủ 60 phút."; return; }
        status.textContent = "Đang kiểm tra lịch và giá…";
        timer = setTimeout(async () => {
            try {
                const result = await read("/portal/pricing/preview", fields());
                if (generation !== epoch || !result) return;
                const q = result.quote;
                price.textContent = "Giá gốc " + vnd.format(q.original) + " · Giảm " + q.discountPercent + "% (" + vnd.format(q.discount) +
                    ")\nTổng " + vnd.format(q.final) + " · Cọc dự kiến " + vnd.format(q.deposit);
                revision = result.revision; status.textContent = notice || ""; next.disabled = false;
            } catch (error) { if (generation === epoch) status.textContent = error.message; }
        }, 250);
    }
    async function load(previous, notice) {
        const epoch = reset();
        courts.replaceChildren(); rows = []; selected = null; selection.textContent = "Chưa chọn sân";
        status.textContent = "Đang tải sân…"; retry.hidden = true;
        if (!branch.value) { status.textContent = "Chưa có chi nhánh hoạt động."; return; }
        try {
            const data = await read("/api/availability?" + new URLSearchParams({ branchId: branch.value, date: date.value }));
            if (epoch !== generation || !data) return;
            rows = data.courts;
            for (const row of rows) {
                const heading = document.createElement("h2"), strip = document.createElement("div");
                heading.textContent = row.name + " · " + (row.type === "Standard" ? "Tiêu chuẩn" : row.type); strip.className = "slots";
                row.slots.forEach((state, index) => {
                    const button = document.createElement("button");
                    button.textContent = time(index) + " " + ({ free: "Trống", occupied: "Đã đặt", late: "Quá hạn" })[state];
                    button.dataset.court = row.id; button.dataset.index = index;
                    button.setAttribute("aria-label", row.name + " " + button.textContent); button.setAttribute("aria-pressed", "false");
                    button.disabled = state !== "free";
                    button.onclick = () => change(selectInterval(selected, row.id, index, row.slots));
                    strip.append(button);
                });
                strip.addEventListener("keydown", event => {
                    const button = event.target.closest("button");
                    if (!button || button.disabled) return;
                    if (event.key === "Enter" || event.key === " ") {
                        event.preventDefault();
                        if (!event.repeat) button.click();
                    } else if (event.key === "ArrowRight" || event.key === "ArrowLeft") {
                        event.preventDefault();
                        const step = event.key === "ArrowRight" ? 1 : -1;
                        for (let i = Number(button.dataset.index) + step; i >= 0 && i < row.slots.length; i += step) {
                            if (!strip.children[i].disabled) { strip.children[i].focus(); break; }
                        }
                    }
                });
                courts.append(heading, strip);
            }
            status.textContent = notice || (rows.length ? "" : "Chi nhánh chưa có sân hoạt động.");
            if (previous) {
                const row = rows.find(r => r.id === previous.court);
                if (row && row.slots.slice(previous.first, previous.last + 1).every(s => s === "free")) change(previous, notice);
                else status.textContent = "Khung giờ trước đó không còn khả dụng.";
            }
        } catch (error) {
            if (epoch === generation) { status.textContent = error.message; retry.hidden = false; }
        }
    }
    next.onclick = async () => {
        if (!revision || next.disabled) return;
        const epoch = generation;
        next.disabled = true;
        try {
            const data = await read("/portal/booking/draft", { ...fields(), revision });
            if (epoch === generation && data) location.assign(data.url);
        } catch (error) {
            if (epoch !== generation) return;
            if (error.code === "BKG_STALE") {
                const candidate = selected;
                await load(candidate, error.message);
            } else {
                await load(null, error.message);
            }
        }
    };
    retry.onclick = branch.onchange = date.onchange = () => load();
    const initial = el("search").dataset;
    load(initial.court ? { court: +initial.court, first: +initial.first, anchor: +initial.first, last: +initial.last } : null);
    window.addEventListener("pageshow", e => { if (e.persisted) load(selected); });
}
if (typeof document !== "undefined") mount();
