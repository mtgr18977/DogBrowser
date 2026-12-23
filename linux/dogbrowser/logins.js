// Finds login forms, for the saved passwords of the Linux app. It runs in Dog's own JavaScript world
// (see OUR_WORLD in web.py), so the page can neither see it nor send messages in its name.
// It never fills anything by itself: only when Dog calls __dogFill, after the user agreed.
(() => {
    'use strict';
    if (window !== window.top || window.__dogFill) return;
    if (location.protocol !== 'https:' && !/^(localhost|127\.0\.0\.1)$/.test(location.hostname)) return;
    const post = (m) => window.chrome.webview.postMessage(m);

    const visible = (e) => !e.disabled && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
    const hint = (e) => (e.getAttribute('autocomplete') || '').toLowerCase();
    const passwords = () => [...document.querySelectorAll('input[type=password]')]
        .filter((e) => visible(e) && !/cc-|one-time-code/.test(hint(e)));
    const isUser = (e) => /username/.test(hint(e)) && visible(e);
    const usernames = () => [...document.querySelectorAll('input[autocomplete*=username i]')].filter(isUser);

    // The field for the account: the one that says so, or the last text field before the password.
    function userFieldFor(password) {
        const scope = password.form || document;
        const fields = [...scope.querySelectorAll('input')].filter(
            (e) => ['text', 'email', 'tel', ''].includes(e.getAttribute('type') || '') && visible(e));
        return fields.find((e) => /username/.test(hint(e))) || fields.find((e) => /email/.test(hint(e)))
            || fields.filter((e) => e.compareDocumentPosition(password) & Node.DOCUMENT_POSITION_FOLLOWING).pop() || null;
    }

    // A form that changes the password has the old one, the new one and the new one again.
    function chosenPassword(fields) {
        const filled = fields.filter((e) => e.value);
        const last = filled.at(-1);
        return filled.find((e) => /new-password/.test(hint(e)))
            || (filled.length > 1 && last.value === filled.at(-2).value ? last : filled[0]);
    }

    // ---- what the user sends ----
    let sent = '';
    function report() {
        const password = chosenPassword(passwords());
        const user = password ? userFieldFor(password) : usernames()[0];
        // The second step of a login often repeats the account in a hidden field.
        const hidden = password && !user && document.querySelector('input[autocomplete*=username i], input[type=email]');
        const message = {
            type: 'login-sent', origin: location.origin,
            username: ((user || hidden || {}).value || '').trim(), password: password ? password.value : '',
        };
        const key = message.username + '\n' + message.password;
        if (key === '\n' || key === sent) return;
        sent = key;
        post(message);
    }
    const isButton = (e) => e instanceof Element && e.closest('button, input[type=submit], input[type=button], [role=button]');
    addEventListener('submit', report, true);
    addEventListener('click', (e) => { if (e.isTrusted && isButton(e.target)) report(); }, true);
    addEventListener('keydown', (e) => {
        if (e.isTrusted && e.key === 'Enter' && e.target instanceof HTMLInputElement) report();
    }, true);

    // ---- whether there is a form ----
    let last = null, timer = 0;
    function look() {
        timer = 0;
        const now = passwords().length ? 'password' : usernames().length ? 'username' : '';
        if (now === last) return;
        last = now;
        post({ type: 'login-form', origin: location.origin, form: now });
    }
    const soon = () => { if (!timer) timer = setTimeout(look, 400); };
    function start() {
        new MutationObserver(soon).observe(document.documentElement,
            { childList: true, subtree: true, attributes: true, attributeFilter: ['type', 'style', 'class', 'hidden'] });
        soon();
    }
    if (document.readyState === 'loading') addEventListener('DOMContentLoaded', start); else start();

    // ---- filling ----
    function put(field, value) {
        field.focus();
        field.value = value;
        for (const type of ['input', 'change']) field.dispatchEvent(new Event(type, { bubbles: true }));
    }
    window.__dogFill = (origin, username, password) => {
        if (location.origin !== origin) return false;
        const field = passwords().find((e) => !/new-password/.test(hint(e))) || passwords()[0];
        const user = field ? userFieldFor(field) : usernames()[0];
        if (user && username && !user.readOnly) put(user, username);
        if (field) put(field, password);
        return !!(field || user);
    };
})();
