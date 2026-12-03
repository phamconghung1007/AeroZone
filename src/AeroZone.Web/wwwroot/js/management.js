const confirmation = document.querySelector("#manage-confirm");
let pending = null;

document.addEventListener("submit", event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.hasAttribute("data-mutation")) return;
    if (form.dataset.submitting === "true") {
        event.preventDefault();
        return;
    }
    if (form.dataset.confirm && form.dataset.confirmed !== "true" && confirmation?.showModal) {
        event.preventDefault();
        if (pending) return;
        pending = { form, button: event.submitter };
        confirmation.querySelector("#confirm-message").textContent = form.dataset.confirm;
        confirmation.returnValue = "cancel";
        confirmation.showModal();
        return;
    }
    form.dataset.submitting = "true";
    form.setAttribute("aria-busy", "true");
});

confirmation?.addEventListener("close", () => {
    const request = pending;
    pending = null;
    if (request && confirmation.returnValue === "confirm") {
        request.form.dataset.confirmed = "true";
        request.form.requestSubmit(request.button || undefined);
    }
});

const hideSecret = () => document.querySelector("[data-secret]")?.replaceChildren();
document.querySelector("[data-dismiss-secret]")?.addEventListener("click", hideSecret);
window.addEventListener("pagehide", hideSecret);
window.addEventListener("pageshow", event => {
    if (!event.persisted) return;
    hideSecret();
    document.querySelectorAll("[data-mutation]").forEach(form => {
        delete form.dataset.submitting;
        delete form.dataset.confirmed;
        form.removeAttribute("aria-busy");
    });
});
