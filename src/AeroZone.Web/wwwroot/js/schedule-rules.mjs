export const OPEN_MINUTE = 360;
export const CLOSE_MINUTE = 1440;
export const SLOT_MINUTES = 30;
export const SLOT_COUNT = (CLOSE_MINUTE - OPEN_MINUTE) / SLOT_MINUTES;
const MINUTE_MS = 60_000;

const statuses = ["Pending", "Confirmed", "CheckedIn", "Completed", "NoShow"];

const money = new Intl.NumberFormat("vi-VN", {
    style: "currency", currency: "VND", maximumFractionDigits: 2
});
export const formatMoney = value => money.format(value);
export const displayDate = iso => iso.split("-").reverse().join("/");
export function shiftDate(iso, days) {
    const date = new Date(`${iso}T00:00:00Z`);
    if (!Number.isFinite(date.getTime()) || date.toISOString().slice(0, 10) !== iso) return null;
    date.setUTCDate(date.getUTCDate() + days);
    const result = Number.isNaN(date.getTime()) ? "" : date.toISOString().slice(0, 10);
    return /^\d{4}-\d{2}-\d{2}$/.test(result) && result >= "0001-01-01" && result <= "9999-12-30" ? result : null;
}

export function slotTime(slot) {
    const minute = OPEN_MINUTE + slot * SLOT_MINUTES;
    return `${String(Math.floor(minute / 60)).padStart(2, "0")}:${String(minute % 60).padStart(2, "0")}`;
}

export function isPastSlot(date, slot, serverTime, elapsedMs = 0) {
    return Date.parse(`${date}T00:00:00+07:00`) + (OPEN_MINUTE + slot * SLOT_MINUTES) * MINUTE_MS <
        serverTime + Math.max(elapsedMs, 0);
}

export function vietnamDate(serverTime, elapsedMs = 0) {
    return new Date(serverTime + Math.max(elapsedMs, 0) + 420 * MINUTE_MS).toISOString().slice(0, 10);
}

export function paymentLabelKey({ final, paid, deposit, reservedRefund }) {
    if (reservedRefund > 0) return "PaymentReserved";
    if (final === 0) return "PaymentNoCharge";
    if (paid >= final) return "PaymentFull";
    if (paid === 0) return "PaymentNone";
    if (deposit > 0 && paid >= deposit) return "PaymentDeposit";
    return "PaymentPartial";
}

export function buildColumns(schedule, branchId, date) {
    if (schedule?.branchId !== branchId || schedule.date !== date ||
        schedule.openMinute !== OPEN_MINUTE || schedule.closeMinute !== CLOSE_MINUTE ||
        schedule.slotMinutes !== SLOT_MINUTES || !Array.isArray(schedule.courts) || !Array.isArray(schedule.bookings) ||
        typeof schedule.serverNow !== "string" || !schedule.serverNow.endsWith("+07:00") ||
        !Number.isFinite(Date.parse(schedule.serverNow))) {
        throw new Error("Invalid schedule");
    }

    const columns = new Map();
    for (const court of schedule.courts) {
        if (!Number.isInteger(court.id) || court.id < 1 || columns.has(court.id) || typeof court.name !== "string") {
            throw new Error("Invalid court");
        }
        columns.set(court.id, { court, slots: Array(SLOT_COUNT).fill(null) });
    }
    const ids = new Set();
    for (const booking of schedule.bookings) {
        const { id, courtId, startSlot, spanSlots, status } = booking;
        const column = columns.get(courtId);
        if (!column || !Number.isInteger(id) || id < 1 || ids.has(id) || !statuses.includes(status) ||
            !Number.isInteger(startSlot) || !Number.isInteger(spanSlots) ||
            startSlot < 0 || spanSlots < 1 || startSlot + spanSlots > SLOT_COUNT ||
            [booking.final, booking.paid, booking.deposit, booking.reservedRefund]
                .some(value => !Number.isFinite(value) || value < 0)) {
            throw new Error("Invalid booking");
        }
        ids.add(id);
        for (let slot = startSlot; slot < startSlot + spanSlots; slot++) {
            if (column.slots[slot]) throw new Error("Overlapping bookings");
            column.slots[slot] = booking;
        }
    }
    return [...columns.values()];
}

export function nextTarget(cells, origin, key) {
    if (key === "ArrowLeft" || key === "ArrowRight") {
        const step = key === "ArrowLeft" ? -1 : 1;
        for (let col = origin.col + step; cells[col]; col += step) {
            const target = cells[col][origin.row];
            if (target && target !== origin) return target;
        }
    } else if (key === "ArrowUp" || key === "ArrowDown") {
        const step = key === "ArrowUp" ? -1 : 1;
        const start = step < 0 ? origin.row - 1 : origin.row + origin.span;
        for (let row = start; row >= 0 && row < SLOT_COUNT; row += step) {
            const target = cells[origin.col][row];
            if (target && target !== origin) return target;
        }
    }
    return null;
}

export function createLatestRequest() {
    let pending;
    return {
        cancel() {
            pending?.abort();
            pending = undefined;
        },
        async run(load, apply, fail) {
            pending?.abort();
            const current = new AbortController();
            pending = current;
            try {
                const result = await load(current.signal);
                if (pending === current) apply(result);
            } catch (error) {
                if (pending === current && !current.signal.aborted && error?.name !== "AbortError") fail(error);
            } finally {
                if (pending === current) pending = undefined;
            }
        }
    };
}

export async function requestJson(url, signal, request = fetch) {
    const response = await request(url, {
        signal, credentials: "same-origin", cache: "no-store", redirect: "error",
        headers: { Accept: "application/json" }
    });
    if (!response.ok) throw Object.assign(new Error("Schedule request failed"), { status: response.status });
    if (response.headers.get("content-type")?.split(";")[0].trim().toLowerCase() !== "application/json")
        throw new Error("Unexpected response content type");
    return response.json();
}
