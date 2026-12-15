const receiptStorageKey = "aerozone:online-booking-receipt";

export function onlineReceiptUrl(key) {
    return typeof key === "string" && key.length === 48 && /^[a-z0-9]+$/.test(key)
        ? "/portal/booking/receipt?key=" + key : null;
}

if (typeof document !== "undefined") {
    const recover = document.querySelector("[data-online-recovery]");
    try {
        if (document.querySelector("[data-online-receipt]")) sessionStorage.removeItem(receiptStorageKey);
        const url = onlineReceiptUrl(sessionStorage.getItem(receiptStorageKey));
        if (recover && url) {
            recover.href = url;
            recover.hidden = false;
        }
    } catch {
        // The confirmation and receipt routes also work without session storage.
    }
}

const form = typeof document === "undefined" ? null : document.querySelector("[data-portal-confirm]");
if (form) {
    const checkbox = form.elements.namedItem("updatePhone");
    const proof = form.querySelector("[data-phone-proof]");
    checkbox.addEventListener("change", () => { proof.open = checkbox.checked; });
    form.addEventListener("submit", event => {
        if (form.inert) {
            event.preventDefault();
            return;
        }
        const button = event.submitter;
        if (!button || button.hasAttribute("data-confirm-booking")) {
            form.elements.namedItem("password")?.setAttribute("disabled", "");
            try { sessionStorage.setItem(receiptStorageKey, form.elements.namedItem("requestKey").value); }
            catch { /* Do not prevent a valid confirmation when storage is disabled. */ }
        }
        if (button && !button.hasAttribute("data-confirm-booking")) form.elements.namedItem("code")?.setAttribute("disabled", "");
        form.inert = true;
        form.setAttribute("aria-busy", "true");
    });
    window.addEventListener("pageshow", () => {
        form.inert = false;
        form.removeAttribute("aria-busy");
        form.elements.namedItem("password")?.removeAttribute("disabled");
        form.elements.namedItem("code")?.removeAttribute("disabled");
    });
}
