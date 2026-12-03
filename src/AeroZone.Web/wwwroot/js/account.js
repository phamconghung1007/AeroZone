const input = document.querySelector('#password');
const toggle = document.querySelector('[data-password-toggle]');
if (input && toggle) {
    toggle.hidden = false;
    toggle.addEventListener('click', () => {
        const visible = input.type === 'password';
        input.type = visible ? 'text' : 'password';
        toggle.textContent = visible ? 'Ẩn' : 'Hiện';
        toggle.setAttribute('aria-pressed', String(visible));
    });
}

const form = document.querySelector('[data-login-form]');
const submit = form?.querySelector('[type=submit]');
if (submit) {
    form.addEventListener('submit', () => {
        submit.disabled = true;
        submit.textContent = 'Đang đăng nhập…';
    });
    window.addEventListener('pageshow', () => {
        submit.disabled = false;
        submit.textContent = 'Đăng nhập';
    });
}

const googleForm = document.querySelector('[data-google-form]');
if (googleForm) {
    googleForm.addEventListener('submit', () => {
        googleForm.elements.namedItem('rememberMe').value = String(document.querySelector('#remember').checked);
    });
}
