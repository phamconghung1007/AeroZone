export const QUOTE_DELAY = 250;

export function bookingKey(cryptoSource = globalThis.crypto) {
    const bytes = cryptoSource.getRandomValues(new Uint8Array(16));
    return Array.from(bytes, n => n.toString(16).padStart(2, "0")).join("");
}

export function submissionOutcome(error) {
    if (error.status === 401 || error.status === 403) return "denied";
    if (error.code === "IDEMPOTENCY_CONFLICT") return "key-conflict";
    if (error.status === 429 || error.code === "VAL_CSRF") return "retry";
    if (!error.status || error.status >= 500 || error.code === "BKG_COMMIT_UNKNOWN") return "unknown";
    if (error.status === 409 && ["BKG_OVERLAP", "BKG_CONCURRENCY"].includes(error.code)) return "rejected";
    if (error.status === 422 && /^(?:VAL_|BKG_|PRC_)[A-Z0-9_]+$/.test(error.code ?? "")) return "rejected";
    if (error.status === 404 && error.code === "BKG_COURT_NOT_FOUND") return "rejected";
    return "unknown";
}

export function committedBooking(result, expected) {
    if (!Number.isInteger(result?.id) || result.id <= 0 || typeof result.code !== "string" || !result.code ||
        typeof result.isReplay !== "boolean" || !["Pending", "Confirmed", "CheckedIn", "Completed", "NoShow", "Cancelled"].includes(result.status) ||
        !Number.isInteger(result.court?.branchId) || !Number.isInteger(result.court?.id) ||
        typeof result.start !== "string" || !/^\d{4}-\d{2}-\d{2}T/.test(result.start) ||
        (!result.isReplay && (result.court.branchId !== expected.branchId || result.court.id !== expected.courtId ||
            !result.start.startsWith(expected.date + "T"))) ||
        !["originalAmount", "discountPercent", "finalAmount", "depositAmount"].every(key =>
            Number.isFinite(result[key]) && result[key] >= 0)) throw new Error("Unexpected booking confirmation");
    return result;
}

export function warnBeforeLeaving(event) {
    event.preventDefault();
    event.returnValue = "";
}

export async function bookingResponse(url, { signal, data, type = "application/json" } = {}, request = fetch) {
    const response = await request(url, {
        signal, cache: "no-store", redirect: "error", credentials: "same-origin",
        method: data ? "POST" : "GET", body: data ? new URLSearchParams(data) : undefined,
        headers: { Accept: type }
    });
    const contentType = response.headers.get("content-type")?.split(";")[0].trim().toLowerCase();
    if (!response.ok) {
        const problem = contentType === "application/problem+json" ? await response.json() : {};
        throw Object.assign(new Error(problem.detail ?? ""), {
            status: response.status, code: problem.code, field: problem.field, retryAfter: response.headers.get("retry-after")
        });
    }
    if (contentType !== type) throw new Error("Unexpected booking response");
    return type === "text/html" ? response.text() : response.json();
}
