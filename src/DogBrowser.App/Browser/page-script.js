// Injected into every page by Dog Browser (AddScriptToExecuteOnDocumentCreated).
// The host replaces __DOG_CONFIG__ with JSON before registering the script.
//
// 1. Link clicks: a link opens as a new page in the Farejadas tree (child of this page)
//    instead of replacing it. The host decides where (see NavigationRouter).
//    We listen in the bubble phase on window, so single-page apps that handle their
//    own links (and call preventDefault) keep working in place.
// 2. Cosmetic filtering: asks the host for the hide rules of this page and reports
//    class names and ids so the host can return matching generic rules.
// 3. Shortcuts: forwards Dog Browser shortcuts the page would otherwise swallow.
(() => {
    'use strict';
    if (window.__dogInstalled) return;
    window.__dogInstalled = true;

    const cfg = __DOG_CONFIG__;
    const webview = window.chrome && window.chrome.webview;
    if (!webview) return;
    const post = (m) => { try { webview.postMessage(m); } catch { /* page is unloading */ } };
    const isTop = window.top === window;

    // ---- 1. Links ----
    const host = location.hostname.replace(/^www\./, '');
    const linksInPlace = cfg.linksInPlace.some((d) => host === d || host.endsWith('.' + d));

    function anchorOf(event) {
        for (const node of event.composedPath()) {
            if (node instanceof HTMLAnchorElement || node instanceof HTMLAreaElement) return node;
            if (typeof SVGAElement !== 'undefined' && node instanceof SVGAElement) return node;
        }
        return null;
    }

    function hrefOf(a) {
        if (typeof SVGAElement !== 'undefined' && a instanceof SVGAElement) {
            const raw = a.href && a.href.baseVal;
            return raw ? new URL(raw, document.baseURI).href : '';
        }
        return a.href || '';
    }

    function onClick(event) {
        if (!isTop || event.defaultPrevented) return;
        if (event.button !== 0 && event.button !== 1) return;
        const a = anchorOf(event);
        if (!a || a.hasAttribute('download')) return;
        const href = hrefOf(a);
        if (!/^https?:/i.test(href)) return;

        const url = new URL(href);
        const samePage = url.origin === location.origin && url.pathname === location.pathname && url.search === location.search;
        if (samePage && url.hash) return; // jump within the document

        const ctrl = event.ctrlKey || event.metaKey || event.button === 1;
        const shift = event.shiftKey;
        const alt = event.altKey;
        // Web apps (mail, chat, video) keep plain clicks inside the page.
        if (linksInPlace && !ctrl && !shift) return;

        event.preventDefault();
        event.stopImmediatePropagation();
        post({ type: 'link', url: href, ctrl, shift, alt });
    }

    window.addEventListener('click', onClick, false);
    window.addEventListener('auxclick', (e) => { if (e.button === 1) onClick(e); }, false);

    // ---- 2. Cosmetic filtering ----
    if (isTop && cfg.adblock) {
        const seenClasses = new Set();
        const seenIds = new Set();
        let pendingClasses = [];
        let pendingIds = [];
        let timer = 0;

        const collect = (el) => {
            if (!(el instanceof Element)) return;
            if (el.id && !seenIds.has(el.id)) { seenIds.add(el.id); pendingIds.push(el.id); }
            for (const c of el.classList) {
                if (!seenClasses.has(c)) { seenClasses.add(c); pendingClasses.push(c); }
            }
        };

        const flush = () => {
            timer = 0;
            if (pendingClasses.length === 0 && pendingIds.length === 0) return;
            post({ type: 'classes', classes: pendingClasses, ids: pendingIds });
            pendingClasses = [];
            pendingIds = [];
        };

        const schedule = () => { if (!timer) timer = setTimeout(flush, 300); };

        const start = () => {
            post({ type: 'cosmetic', url: location.href });
            if (!cfg.generic) return;
            document.querySelectorAll('[id],[class]').forEach(collect);
            schedule();
            new MutationObserver((mutations) => {
                for (const m of mutations) {
                    if (m.type === 'attributes') collect(m.target);
                    for (const n of m.addedNodes) {
                        if (!(n instanceof Element)) continue;
                        collect(n);
                        n.querySelectorAll && n.querySelectorAll('[id],[class]').forEach(collect);
                    }
                }
                schedule();
            }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['id', 'class'] });
        };

        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
        else start();
    }

    // ---- 3. Shortcuts the page would swallow ----
    if (isTop) {
        window.addEventListener('keydown', (e) => {
            const ctrl = e.ctrlKey || e.metaKey;
            const k = e.key.toLowerCase();
            let command = null;
            if (ctrl && !e.shiftKey && (k === 'l' || k === 't')) command = 'command-box';
            else if (ctrl && !e.shiftKey && k === 'w') command = 'close-page';
            else if (ctrl && e.shiftKey && k === 't') command = 'reopen';
            else if (ctrl && e.shiftKey && k === 'n') command = 'new-trailhead';
            else if (ctrl && e.shiftKey && k === 'p') command = 'private-window';
            else if (ctrl && e.shiftKey && k === 'b') command = 'toggle-sidebar';
            else if (ctrl && e.shiftKey && k === 'f') command = 'search-trails';
            else if (ctrl && k === 'tab') command = e.shiftKey ? 'previous-page' : 'next-page';
            else if (ctrl && !e.shiftKey && k === 'pagedown') command = 'next-page';
            else if (ctrl && !e.shiftKey && k === 'pageup') command = 'previous-page';
            else if (e.altKey && !ctrl && k === 'arrowup') command = 'parent-page';
            else if (!ctrl && !e.altKey && !e.shiftKey && k === 'f1') command = 'shortcuts';
            else if (ctrl && !e.shiftKey && !e.altKey && k === 'h') command = 'history';
            else if (ctrl && !e.shiftKey && !e.altKey && k === 'j') command = 'downloads';
            else if (!ctrl && !e.altKey && !e.shiftKey && k === 'f9') command = 'reader';
            if (command) {
                e.preventDefault();
                e.stopImmediatePropagation();
                post({ type: 'command', command });
            }
        }, true);
    }
})();
