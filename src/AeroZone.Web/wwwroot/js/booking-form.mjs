import { bookingKey, bookingResponse, committedBooking, QUOTE_DELAY, submissionOutcome, warnBeforeLeaving } from "./booking-request.mjs";
import { createLatestRequest, formatMoney } from "./schedule-rules.mjs";

const element = (tag, text) => {
    const node = document.createElement(tag);
    node.textContent = text;
    return node;
};

function mountBooking(root) {
    if (!root?.dataset.branch) return;
    const labels = JSON.parse(root.dataset.scheduleLabels);
    const dialog = root.querySelector("[data-schedule-panel]");
    const panel = dialog.querySelector("[data-panel-body]");
    const heading = dialog.querySelector("[data-panel-title]");
    const notice = root.querySelector("[data-booking-notice]");
    const formRequest = createLatestRequest();
    const invalidate = () => root.dispatchEvent(new Event("aerozone:schedule-invalidate"));
    const isDenied = error => error.status === 401 || error.status === 403;
    const isTaken = error => error.code === "BKG_OVERLAP" || error.code === "BKG_CONCURRENCY";
    const errorText = error => error.status === 429 ? labels.BookingRateLimit : error.message || labels.RequestFailed;
    let closeForm;
    let detachForm;
    let hasSubmission;
    let carry;

    function clear() {
        formRequest.cancel();
        detachForm?.();
        detachForm = undefined;
        closeForm = undefined;
        hasSubmission = undefined;
        dialog.classList.remove("counter-booking");
    }

    function denied(status) {
        const pending = hasSubmission?.();
        clear();
        carry = undefined;
        notice.hidden = !pending;
        notice.textContent = pending ? labels.BookingCheckAfterLogin : "";
        root.dispatchEvent(new CustomEvent("aerozone:booking-denied", { detail: status }));
    }

    root.addEventListener("aerozone:schedule-denied", event => denied(event.detail));
    dialog.addEventListener("cancel", event => {
        if (closeForm && !closeForm()) event.preventDefault();
    });
    dialog.addEventListener("submit", event => {
        if (event.target.method === "dialog" && closeForm && !closeForm()) event.preventDefault();
    });
    dialog.addEventListener("close", () => {
        if (!dialog.open) clear();
    });

    root.addEventListener("aerozone:schedule-select", event => {
        if (hasSubmission?.()) {
            closeForm?.();
            return;
        }
        const { branchId, courtId, date, slotIndex } = event.detail;
        clear();
        const selection = carry?.branchId === branchId ? carry : undefined;
        carry = undefined;
        notice.hidden = true;
        notice.textContent = "";
        const query = new URLSearchParams({ branchId, court: courtId, date, slot: slotIndex });
        dialog.classList.add("counter-booking");
        heading.textContent = labels.BookingNew;
        panel.replaceChildren(element("p", labels.Loading));
        if (!dialog.open) dialog.showModal();
        void formRequest.run(signal => bookingResponse(`/ops/bookings/new?${query}`, { signal, type: "text/html" }),
            markup => {
                const documentFragment = new DOMParser().parseFromString(markup, "text/html");
                const form = documentFragment.querySelector("form[data-counter-form]");
                if (!form || documentFragment.body.children.length !== 1) throw new Error(labels.RequestFailed);
                panel.replaceChildren(form);
                setupForm(form, branchId, date, selection);
            }, error => {
                if (isDenied(error)) return denied(error.status);
                panel.replaceChildren(element("p", errorText(error)));
                if (isTaken(error) || error.status === 404) invalidate();
            });
    });

    function setupForm(form, branchId, date, selection) {
        const find = attribute => form.querySelector(`[data-${attribute}]`);
        const input = name => form.elements.namedItem(name);
        const end = input("end");
        const fieldset = find("booking-inputs");
        const search = find("booking-search");
        const suggestions = find("booking-suggestions");
        const customerLabel = find("booking-customer");
        const quotePanel = find("booking-quote");
        const status = find("booking-status");
        const submit = form.querySelector('button[type="submit"]');
        const recover = find("booking-recover");
        const discard = find("booking-discard");
        const quickMessage = find("quick-message");
        const previewRequest = createLatestRequest();
        const lookupRequest = createLatestRequest();
        const customerWrite = createLatestRequest();
        const csrf = input("__RequestVerificationToken").value;
        let customer;
        let quote;
        let draft;
        let previewTimer;
        let searchTimer;
        let busy = false;
        let dirty = false;
        let customerGeneration = 0;

        const withToken = data => ({ ...data, __RequestVerificationToken: csrf });
        const slot = () => ({ courtId: input("courtId").value, date, start: input("start").value, end: end.value,
            customerId: customer.id, ...(customer.proof ? { lookupProof: customer.proof } : {}) });
        const configureSubmit = () => {
            submit.disabled = busy || !!draft || !quote || !input("name").value.trim();
            fieldset.disabled = busy || !!draft;
            recover.hidden = !draft || draft.conflict;
            recover.disabled = busy;
            if (busy || draft && !draft.conflict) window.addEventListener("beforeunload", warnBeforeLeaving);
            else window.removeEventListener("beforeunload", warnBeforeLeaving);
        };

        function showError(error, target = status) {
            if (isDenied(error)) return denied(error.status);
            const field = error.field?.toLowerCase();
            const explicit = [...form.querySelectorAll("[data-booking-error]")]
                .find(node => node.dataset.bookingError.toLowerCase() === field);
            if (explicit && target === status) {
                explicit.textContent = errorText(error);
                const control = input(explicit.dataset.bookingError) ?? search;
                control.setAttribute("aria-invalid", "true");
            } else target.textContent = errorText(error);
        }

        function clearErrors() {
            for (const item of form.querySelectorAll("[data-booking-error]")) item.textContent = "";
            for (const item of form.querySelectorAll("[aria-invalid]")) item.removeAttribute("aria-invalid");
        }

        function renderQuote(value) {
            quote = value;
            const rows = element("dl", "");
            for (const [label, amount] of [
                [labels.BookingDuration, `${value.durationMinutes} ${labels.BookingMinutes}`],
                [labels.Original, formatMoney(value.originalAmount)], [labels.Discount, `${value.discountPercent}%`],
                [labels.BookingSavings, formatMoney(value.discountAmount)], [labels.BookingTotal, formatMoney(value.finalAmount)],
                [labels.BookingDeposit, formatMoney(value.depositAmount)]
            ]) rows.append(element("dt", label), element("dd", amount));
            const details = element("details", "");
            const blocks = element("ul", "");
            for (const block of value.blocks) {
                const start = block.start.slice(11, 16);
                const finish = block.end.slice(0, 10) === date ? block.end.slice(11, 16) : "24:00";
                blocks.append(element("li", `${start}–${finish} · ${formatMoney(block.amount)}`));
            }
            details.append(element("summary", labels.BookingBlocks), blocks);
            quotePanel.replaceChildren(element("p", labels.BookingQuoteEstimate), rows, details);
            configureSubmit();
        }

        function schedulePreview() {
            clearTimeout(previewTimer);
            previewRequest.cancel();
            quote = undefined;
            clearErrors();
            configureSubmit();
            quotePanel.textContent = customer ? labels.BookingQuoteLoading : labels.BookingChooseCustomer;
            if (!customer || draft) return;
            const data = withToken(slot());
            previewTimer = setTimeout(() => void previewRequest.run(
                signal => bookingResponse("/api/pricing/preview", { signal, data }), renderQuote, error => {
                    quotePanel.textContent = "";
                    showError(error);
                    if (isTaken(error)) invalidate();
                }), QUOTE_DELAY);
        }

        function choose(value, exactPhone) {
            customerGeneration++;
            clearTimeout(searchTimer);
            lookupRequest.cancel();
            suggestions.replaceChildren();
            const name = value.maskedName ?? value.name;
            customer = { id: value.id, proof: value.bookingSelectionProof, display: name };
            customerLabel.textContent = name;
            input("name").value = value.name ?? "";
            input("phone").value = value.phone ?? exactPhone ?? "";
            dirty = true;
            status.textContent = value.maskedName ? labels.BookingManualContact : "";
            if (value.maskedName) input("name").focus();
            else end.focus();
            schedulePreview();
        }

        function renderChoices(values) {
            suggestions.replaceChildren();
            if (!values.length) suggestions.append(element("li", labels.BookingNoCustomers));
            for (const value of values) {
                const row = element("li", "");
                const button = element("button", value.phone ? `${value.name} · ${value.phone}` : value.name);
                button.type = "button";
                button.className = "quiet";
                button.addEventListener("click", () => choose(value));
                row.append(button);
                suggestions.append(row);
            }
        }

        function searchCustomers() {
            clearTimeout(searchTimer);
            lookupRequest.cancel();
            suggestions.replaceChildren();
            const query = search.value.trim();
            if (query.length < 2 || query.length > 100) return;
            searchTimer = setTimeout(() => void lookupRequest.run(
                signal => bookingResponse(`/api/customers/search?${new URLSearchParams({ q: query })}`, { signal }),
                renderChoices, showError), QUOTE_DELAY);
        }

        function lookup(phone, target = status) {
            customerGeneration++;
            clearTimeout(searchTimer);
            suggestions.replaceChildren();
            void lookupRequest.run(signal => bookingResponse("/api/customers/exact-phone", {
                signal, data: withToken({ phone })
            }), value => {
                if (value.active && value.bookingSelectionProof) choose(value, phone);
                else target.textContent = labels.BookingNoCustomers;
            }, error => showError(error, target));
        }

        find("booking-exact").addEventListener("click", () => lookup(search.value.trim()));
        search.addEventListener("input", () => {
            customerGeneration++;
            if (customer) {
                customer = undefined;
                customerLabel.textContent = "";
                schedulePreview();
            }
            searchCustomers();
        });
        search.addEventListener("keydown", event => {
            if (event.key === "Enter") {
                event.preventDefault();
                suggestions.querySelector("button")?.click();
            }
            if (event.key === "ArrowDown") suggestions.querySelector("button")?.focus();
        });
        find("quick-save").addEventListener("click", event => {
            const button = event.currentTarget;
            const name = find("quick-name").value;
            const phone = find("quick-phone").value;
            const generation = ++customerGeneration;
            clearTimeout(searchTimer);
            lookupRequest.cancel();
            suggestions.replaceChildren();
            button.disabled = true;
            quickMessage.textContent = labels.Loading;
            void customerWrite.run(signal => bookingResponse("/api/customers/quick-add", {
                signal, data: withToken({ branchId, name, phone })
            }), value => {
                button.disabled = false;
                if (generation !== customerGeneration) {
                    quickMessage.textContent = labels.BookingCustomerSaved;
                    return;
                }
                quickMessage.textContent = "";
                find("booking-quick").open = false;
                choose(value);
            }, error => {
                button.disabled = false;
                showError(error, quickMessage);
                if (generation === customerGeneration && (error.code === "CUS_PHONE_DUP" || error.code === "CUS_CONTACT_DUP")) {
                    search.value = phone;
                    searchCustomers();
                    search.focus();
                }
            });
        });

        async function send() {
            if (!draft || busy || draft.conflict) return;
            busy = true;
            configureSubmit();
            status.textContent = labels.BookingSending;
            try {
                const response = await bookingResponse("/ops/bookings", { data: withToken(draft.payload) });
                const saved = committedBooking(response, { branchId, date, courtId: Number(draft.payload.courtId) });
                const changed = ["originalAmount", "discountPercent", "finalAmount", "depositAmount"]
                    .some(key => saved[key] !== draft.quote[key]);
                if (!form.isConnected) return;
                notice.textContent = `${labels.BookingSaved} ${saved.code} · ${formatMoney(saved.finalAmount)}${changed ? ` · ${labels.BookingPriceChanged}` : ""}`;
                notice.hidden = false;
                dialog.close();
                clear();
                root.dispatchEvent(new CustomEvent("aerozone:schedule-booking-saved", {
                    detail: { id: saved.id, branchId: saved.court.branchId, date: saved.start.slice(0, 10), notice: notice.textContent }
                }));
            } catch (error) {
                if (!form.isConnected) return;
                const outcome = submissionOutcome(error);
                if (outcome === "denied") return denied(error.status);
                if (outcome === "rejected") {
                    const contactError = ["name", "phone", "notes"].includes(error.field?.toLowerCase());
                    quote = contactError ? draft.quote : undefined;
                    draft = undefined;
                    if (!quote) quotePanel.textContent = "";
                    status.textContent = isTaken(error) ? labels.BookingTaken : errorText(error);
                    showError(error);
                    if (isTaken(error)) invalidate();
                } else if (outcome === "key-conflict") {
                    draft.conflict = true;
                    status.textContent = labels.BookingKeyConflict;
                    invalidate();
                } else {
                    status.textContent = outcome === "retry" ? errorText(error) : labels.BookingUnknown;
                }
            } finally {
                busy = false;
                if (form.isConnected) configureSubmit();
            }
        }

        form.addEventListener("submit", event => {
            event.preventDefault();
            if (submit.disabled || !quote || draft || busy) return;
            clearErrors();
            draft = {
                payload: Object.freeze({ ...slot(), name: input("name").value, phone: input("phone").value,
                    notes: input("notes").value, requestKey: bookingKey() }),
                quote
            };
            void send();
        });
        recover.addEventListener("click", send);
        hasSubmission = () => busy || !!draft;
        const endControls = element("span", "");
        endControls.className = "booking-end-controls";
        const endLabel = end.closest("label");
        endLabel.replaceWith(endControls);
        const earlier = element("button", "−");
        const later = element("button", "+");
        for (const [button, offset] of [[earlier, -1], [later, 1]]) {
            button.type = "button";
            button.className = "quiet";
            button.setAttribute("aria-label", `${labels.End} · ${offset < 0 ? "−" : "+"} 30 ${labels.BookingMinutes}`);
            button.dataset.endStep = String(offset);
            const step = () => {
                const next = end.selectedIndex + offset;
                if (next < 0 || next >= end.options.length) return;
                end.selectedIndex = next;
                end.dispatchEvent(new Event("change", { bubbles: true }));
            };
            button.addEventListener("click", step);
            button.addEventListener("keydown", event => {
                if (event.repeat || !["Enter", " "].includes(event.key)) return;
                event.preventDefault();
                if (!button.matches(":disabled")) step();
            });
        }
        endControls.append(earlier, endLabel, later);
        end.addEventListener("change", schedulePreview);
        form.addEventListener("input", () => {
            dirty = true;
            configureSubmit();
        });
        closeForm = () => {
            if (busy || draft && !draft.conflict) {
                status.textContent = busy ? labels.BookingSending : labels.BookingUnknown;
                if (!busy) recover.focus();
                return false;
            }
            if (!dirty) return true;
            discard.hidden = false;
            find("booking-keep").focus();
            return false;
        };
        find("booking-discard-confirm").addEventListener("click", () => dialog.close());
        find("booking-keep").addEventListener("click", () => {
            discard.hidden = true;
            end.focus();
        });
        detachForm = () => {
            window.removeEventListener("beforeunload", warnBeforeLeaving);
            clearTimeout(searchTimer);
            clearTimeout(previewTimer);
            lookupRequest.cancel();
            previewRequest.cancel();
            customerWrite.cancel();
        };
        if (selection) {
            customer = selection.customer;
            customerLabel.textContent = customer?.display ?? "";
            input("name").value = selection.name;
            input("phone").value = selection.phone;
            input("notes").value = selection.notes;
            dirty = true;
        }
        find("booking-reselect").addEventListener("click", () => {
            carry = { branchId, customer, name: input("name").value, phone: input("phone").value, notes: input("notes").value };
            dialog.close();
            invalidate();
        });
        schedulePreview();
        end.focus();
    }
}

if (typeof document !== "undefined") mountBooking(document.querySelector("[data-schedule]"));
