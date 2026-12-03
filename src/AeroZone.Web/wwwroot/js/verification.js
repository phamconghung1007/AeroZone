const resend = document.querySelector("[data-resend]");
const expiry = document.querySelector("[data-expires]");

function updateVerificationClock() {
    const now = Math.floor(Date.now() / 1000);
    if (resend) {
        const remaining = Math.max(0, Number(resend.dataset.resend) - now);
        resend.disabled = remaining > 0;
        resend.textContent = remaining > 0 ? `Gửi lại mã sau ${remaining} giây` : "Gửi lại mã";
    }
    if (expiry) {
        const remaining = Math.max(0, Number(expiry.dataset.expires) - now);
        const seconds = String(remaining % 60).padStart(2, "0");
        expiry.textContent = remaining > 0 ? `Mã hết hạn sau ${Math.floor(remaining / 60)}:${seconds}` : "Mã đã hết hạn.";
    }
}

updateVerificationClock();
if (resend || expiry) {
    setInterval(updateVerificationClock, 1000);
}
