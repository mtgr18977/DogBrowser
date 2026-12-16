// Dog Browser reading mode. Wrapped by ReaderScript.cs, which supplies `Readability`
// (Mozilla's, vendored next to this file) and calls the returned object's toggle(cfg).
//
// The reading page is an overlay on top of the page itself, inside an open shadow root:
// the page keeps its node in the Farejadas, its scroll and its state, and closing the
// reading mode is instant. Nothing here uses innerHTML or <style> elements, so pages with
// a strict CSP or Trusted Types (Google, GitHub...) still work: the article's nodes are
// imported from a parsed copy of the document and the CSS is a constructed stylesheet.
'use strict';

const THEMES = ['auto', 'light', 'sepia', 'dark'];
const THEME_NAMES = { auto: 'Automático', light: 'Claro', sepia: 'Sépia', dark: 'Escuro' };
const WIDTHS = ['narrow', 'medium', 'wide'];
const WIDTH_NAMES = { narrow: 'Estreita', medium: 'Média', wide: 'Larga' };
const FONTS = { serif: '"Sitka Text", Cambria, Georgia, serif', sans: '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif' };
const UI_FONT = '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif';
const WORDS_PER_MINUTE = 230;

let cfg = null;
let host = null;
let root = null;
let wrap = null;
let panel = null;
let scroller = null;
let progress = null;
let savedOverflow = null;
let keyHandler = null;

const post = (m) => { try { window.chrome.webview.postMessage(m); } catch { /* no host */ } };

function el(tag, attrs, ...children) {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs || {})) {
        if (v === null || v === undefined || v === false) continue;
        if (k === 'class') e.className = v;
        else if (k === 'text') e.textContent = v;
        else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
        else e.setAttribute(k, v === true ? '' : v);
    }
    for (const c of children) if (c) e.append(c);
    return e;
}

// ---- parsing ----

function parse() {
    const copy = document.cloneNode(true);
    // Keep the article as nodes (serializer), so no HTML string is ever parsed back.
    const reader = new Readability(copy, { charThreshold: 300, serializer: (node) => node });
    const a = reader.parse();
    if (!a || !a.content || (a.textContent || '').trim().length < 250) return null;
    return a;
}

/** Drops anything that could run code or fight the overlay. The content came from this page, but stay tidy. */
function clean(node) {
    node.querySelectorAll('script, style, link, meta, noscript, object, embed, form, input, button, select, textarea').forEach((n) => n.remove());
    for (const e of node.querySelectorAll('*')) {
        for (const attr of [...e.attributes]) {
            const name = attr.name.toLowerCase();
            if (name.startsWith('on') || name === 'style' || name === 'class') e.removeAttribute(attr.name);
            else if ((name === 'href' || name === 'src' || name === 'action' || name === 'formaction') && /^\s*javascript:/i.test(attr.value)) e.removeAttribute(attr.name);
        }
        if (e.tagName === 'IMG') {
            e.setAttribute('loading', 'lazy');
            e.removeAttribute('width');
            e.removeAttribute('height');
        }
        if (e.tagName === 'IFRAME') e.setAttribute('loading', 'lazy');
    }
    return node;
}

function readingMinutes(text) {
    const words = (text || '').trim().split(/\s+/).filter(Boolean).length;
    return Math.max(1, Math.round(words / WORDS_PER_MINUTE));
}

function formatDate(value) {
    if (!value) return '';
    const d = new Date(value);
    if (isNaN(d)) return '';
    try { return d.toLocaleDateString('pt-BR', { day: 'numeric', month: 'long', year: 'numeric' }); } catch { return ''; }
}

// ---- look ----

const READER_CSS = `
:host { all: initial; }
* { box-sizing: border-box; }
.wrap {
  position: fixed; inset: 0; display: flex; flex-direction: column;
  background: var(--bg); color: var(--text);
  font-family: ${UI_FONT}; color-scheme: var(--scheme);
  animation: in 140ms ease-out;
}
@keyframes in { from { opacity: 0; } to { opacity: 1; } }
@media (prefers-reduced-motion: reduce) { .wrap { animation: none; } }
.progress { position: absolute; top: 0; left: 0; height: 2px; width: 0; background: var(--link); z-index: 3; }
.top {
  position: absolute; top: 0; left: 0; right: 0; z-index: 2;
  display: flex; align-items: center; gap: 4px; padding: 10px 14px 10px 20px;
  background: color-mix(in srgb, var(--bg) 88%, transparent); backdrop-filter: blur(8px);
  border-bottom: 1px solid transparent; transition: border-color 120ms;
}
.top.scrolled { border-bottom-color: var(--divider); }
.where { flex: 1; min-width: 0; font-size: 12px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.icon {
  all: unset; box-sizing: border-box; width: 32px; height: 32px; border-radius: 6px; display: grid; place-items: center;
  color: var(--text); font: 600 14px ${UI_FONT}; cursor: default;
}
.icon:hover, .icon[aria-expanded="true"] { background: var(--surface); }
.icon:focus-visible, .chip:focus-visible, .swatch:focus-visible { outline: 2px solid var(--link); outline-offset: 2px; }
.icon svg { width: 16px; height: 16px; stroke: currentColor; fill: none; stroke-width: 1.6; stroke-linecap: round; }
.panel {
  position: absolute; top: 50px; right: 14px; z-index: 4; width: 264px; padding: 14px;
  background: var(--bg); color: var(--text); border: 1px solid var(--divider); border-radius: 10px;
  box-shadow: 0 8px 28px rgba(0,0,0,.16); display: grid; gap: 14px;
}
.panel[hidden] { display: none; }
.label { font-size: 11px; color: var(--muted); margin-bottom: 6px; }
.row { display: flex; gap: 4px; align-items: center; }
.chip {
  all: unset; box-sizing: border-box; flex: 1; text-align: center; padding: 6px 4px; border-radius: 6px;
  font: 13px ${UI_FONT}; color: var(--text); background: var(--surface); border: 1px solid transparent;
}
.chip:hover { border-color: var(--divider); }
.chip[aria-pressed="true"] { border-color: var(--link); color: var(--link); }
.chip.serif { font-family: ${FONTS.serif}; }
.size { flex: 0 0 auto; min-width: 40px; text-align: center; font-size: 13px; color: var(--muted); }
.swatch {
  all: unset; box-sizing: border-box; width: 34px; height: 34px; border-radius: 50%; margin-right: 8px;
  border: 1px solid var(--divider); display: grid; place-items: center; font: 600 12px ${UI_FONT};
}
.swatch[aria-pressed="true"] { box-shadow: 0 0 0 2px var(--bg), 0 0 0 4px var(--link); }
.scroll { flex: 1; overflow: auto; outline: none; padding: 72px 24px 96px; scroll-behavior: auto; }
article {
  margin: 0 auto; max-width: var(--line);
  font-family: var(--font); font-size: var(--size); line-height: 1.65; color: var(--text);
  overflow-wrap: break-word; hyphens: auto; text-rendering: optimizeLegibility;
}
.site { font: 600 12px ${UI_FONT}; letter-spacing: .06em; text-transform: uppercase; color: var(--link); margin: 0 0 12px; }
h1.title { font-size: 1.9em; line-height: 1.2; margin: 0 0 14px; font-weight: 700; letter-spacing: -.01em; }
.meta { font: 13px ${UI_FONT}; color: var(--muted); margin: 0 0 32px; padding-bottom: 24px; border-bottom: 1px solid var(--divider); }
.content p, .content ul, .content ol, .content blockquote, .content pre, .content figure, .content table { margin: 0 0 1.1em; }
.content h2, .content h3, .content h4 { line-height: 1.3; margin: 1.6em 0 .6em; }
.content h2 { font-size: 1.35em; } .content h3 { font-size: 1.15em; } .content h4 { font-size: 1em; }
.content a { color: var(--link); text-decoration: underline; text-decoration-thickness: 1px; text-underline-offset: 2px; }
.content img, .content video, .content svg, .content picture { max-width: 100%; height: auto; border-radius: 4px; }
.content iframe { max-width: 100%; border: 0; border-radius: 4px; }
.content figure { margin-left: 0; margin-right: 0; }
.content figcaption, .content small { font: 13px/1.5 ${UI_FONT}; color: var(--muted); margin-top: 6px; }
.content blockquote { margin-left: 0; padding-left: 1em; border-left: 3px solid var(--link); color: var(--muted); }
.content pre, .content code { font-family: "Cascadia Mono", Consolas, monospace; font-size: .85em; }
.content pre { background: var(--surface); padding: 12px 14px; border-radius: 6px; overflow: auto; line-height: 1.5; }
.content :not(pre) > code { background: var(--surface); padding: .1em .3em; border-radius: 4px; }
.content table { border-collapse: collapse; width: 100%; font: .85em/1.5 ${UI_FONT}; display: block; overflow-x: auto; }
.content th, .content td { border-bottom: 1px solid var(--divider); padding: 6px 8px; text-align: left; vertical-align: top; }
.content hr { border: 0; border-top: 1px solid var(--divider); margin: 2em 0; }
.end { margin: 48px auto 0; max-width: var(--line); padding-top: 20px; border-top: 1px solid var(--divider); font: 13px ${UI_FONT}; color: var(--muted); display: flex; justify-content: space-between; gap: 12px; }
.end button { all: unset; color: var(--link); cursor: default; }
.end button:hover { text-decoration: underline; }
.toast {
  position: fixed; left: 50%; bottom: 28px; transform: translateX(-50%); z-index: 2147483647;
  font: 13px ${UI_FONT}; padding: 10px 16px; border-radius: 8px; background: #1b1b1a; color: #f4f4f2;
  box-shadow: 0 6px 20px rgba(0,0,0,.25); animation: in 140ms ease-out;
}
`;

let sheet = null;
function styles() {
    if (!sheet) { sheet = new CSSStyleSheet(); sheet.replaceSync(READER_CSS); }
    return [sheet];
}

/** Inline styles through the CSSOM: a page's CSP blocks style attributes, not this. */
function pin(e, props) {
    e.style.setProperty('all', 'initial', 'important');
    for (const [k, v] of Object.entries(props)) e.style.setProperty(k, v, 'important');
}

function svg(paths) {
    const ns = 'http://www.w3.org/2000/svg';
    const s = document.createElementNS(ns, 'svg');
    s.setAttribute('viewBox', '0 0 16 16');
    s.setAttribute('aria-hidden', 'true');
    for (const d of paths) {
        const p = document.createElementNS(ns, 'path');
        p.setAttribute('d', d);
        s.append(p);
    }
    return s;
}

function colorsFor(theme) {
    return cfg.colors[THEMES.includes(theme) ? theme : 'auto'] || cfg.colors.auto;
}

function apply() {
    if (!wrap) return;
    const p = cfg.prefs;
    const c = colorsFor(p.theme);
    const s = wrap.style;
    s.setProperty('--bg', c.bg);
    s.setProperty('--text', c.text);
    s.setProperty('--muted', c.muted);
    s.setProperty('--link', c.link);
    s.setProperty('--divider', c.divider);
    s.setProperty('--surface', c.surface);
    s.setProperty('--scheme', c.dark ? 'dark' : 'light');
    s.setProperty('--size', p.size + 'px');
    s.setProperty('--line', (cfg.lineCh[p.width] || 68) + 'ch');
    s.setProperty('--font', FONTS[p.font] || FONTS.serif);
    if (panel) {
        panel.querySelectorAll('[data-theme]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.theme === p.theme)));
        panel.querySelectorAll('[data-font]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.font === p.font)));
        panel.querySelectorAll('[data-width]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.width === p.width)));
        const size = panel.querySelector('.size');
        if (size) size.textContent = p.size + ' px';
    }
}

function change(patch) {
    Object.assign(cfg.prefs, patch);
    cfg.prefs.size = Math.min(cfg.maxSize, Math.max(cfg.minSize, cfg.prefs.size));
    apply();
    post({ type: 'reader-prefs', ...cfg.prefs });
}

function buildPanel() {
    const swatches = el('div', { class: 'row' });
    for (const t of THEMES) {
        const c = cfg.colors[t];
        const b = el('button', {
            class: 'swatch', 'data-theme': t, title: THEME_NAMES[t], 'aria-label': THEME_NAMES[t],
            onclick: () => change({ theme: t }),
        });
        b.style.background = t === 'auto'
            ? `linear-gradient(135deg, ${cfg.colors.light.bg} 50%, ${cfg.colors.dark.bg} 50%)`
            : c.bg;
        b.style.color = t === 'auto' ? cfg.colors.auto.text : c.text;
        b.textContent = t === 'auto' ? '' : 'Aa';
        swatches.append(b);
    }
    const fonts = el('div', { class: 'row' },
        el('button', { class: 'chip serif', 'data-font': 'serif', text: 'Serifa', onclick: () => change({ font: 'serif' }) }),
        el('button', { class: 'chip', 'data-font': 'sans', text: 'Sem serifa', onclick: () => change({ font: 'sans' }) }));
    const size = el('div', { class: 'row' },
        el('button', { class: 'chip', text: 'A−', 'aria-label': 'Diminuir o texto', onclick: () => change({ size: cfg.prefs.size - 1 }) }),
        el('span', { class: 'size', 'aria-live': 'polite' }),
        el('button', { class: 'chip', text: 'A+', 'aria-label': 'Aumentar o texto', onclick: () => change({ size: cfg.prefs.size + 1 }) }));
    size.lastChild.style.fontSize = '15px';
    const widths = el('div', { class: 'row' });
    for (const w of WIDTHS)
        widths.append(el('button', { class: 'chip', 'data-width': w, text: WIDTH_NAMES[w], onclick: () => change({ width: w }) }));

    const section = (label, row) => el('div', null, el('div', { class: 'label', text: label }), row);
    return el('div', { class: 'panel', hidden: true, role: 'dialog', 'aria-label': 'Aparência da leitura' },
        section('Tema', swatches), section('Fonte', fonts), section('Tamanho do texto', size), section('Largura da coluna', widths));
}

function togglePanel(show) {
    const open = show ?? panel.hidden;
    panel.hidden = !open;
    root.querySelector('.aa').setAttribute('aria-expanded', String(open));
}

// ---- open and close ----

function open(article) {
    const title = (article.title || document.title || '').trim();
    const site = (article.siteName || location.hostname.replace(/^www\./, '')).trim();
    const minutes = readingMinutes(article.textContent);
    const meta = [article.byline && article.byline.trim(), formatDate(article.publishedTime), `${minutes} min de leitura`].filter(Boolean).join(' · ');

    const content = clean(document.importNode(article.content, true));
    content.removeAttribute('id');
    content.className = 'content';
    if (article.dir) content.setAttribute('dir', article.dir);

    progress = el('div', { class: 'progress' });
    panel = buildPanel();
    const top = el('div', { class: 'top' },
        el('div', { class: 'where', text: `${site} · ${minutes} min` }),
        el('button', { class: 'icon aa', title: 'Aparência da leitura', 'aria-label': 'Aparência da leitura', 'aria-expanded': 'false', text: 'Aa', onclick: () => togglePanel() }),
        el('button', { class: 'icon', title: 'Sair do modo de leitura (Esc ou F9)', 'aria-label': 'Sair do modo de leitura', onclick: () => close(true) },
            svg(['M4 4l8 8', 'M12 4l-8 8'])));

    const doc = el('article', { lang: article.lang || document.documentElement.lang || null },
        site ? el('p', { class: 'site', text: site }) : null,
        title ? el('h1', { class: 'title', text: title }) : null,
        el('p', { class: 'meta', text: meta }),
        content);
    const end = el('div', { class: 'end' },
        el('span', { text: location.hostname.replace(/^www\./, '') }),
        el('button', { text: 'Ver a página original', onclick: () => close(true) }));
    scroller = el('div', { class: 'scroll', tabindex: '-1' }, doc, end);
    wrap = el('div', { class: 'wrap', role: 'document', 'aria-label': title || 'Modo de leitura' }, progress, top, panel, scroller);

    scroller.addEventListener('scroll', () => {
        const max = scroller.scrollHeight - scroller.clientHeight;
        progress.style.width = (max > 0 ? Math.min(100, (scroller.scrollTop / max) * 100) : 100) + '%';
        top.classList.toggle('scrolled', scroller.scrollTop > 4);
    }, { passive: true });
    scroller.addEventListener('pointerdown', () => { if (!panel.hidden) togglePanel(false); });

    // Links to a part of this same page: scroll inside the reading view instead.
    wrap.addEventListener('click', (e) => {
        const a = e.composedPath().find((n) => n instanceof HTMLAnchorElement);
        if (!a || !a.hash) return;
        const url = new URL(a.href, location.href);
        if (url.origin !== location.origin || url.pathname !== location.pathname || url.search !== location.search) return;
        e.preventDefault();
        const id = decodeURIComponent(a.hash.slice(1));
        const target = content.querySelector(`[id="${CSS.escape(id)}"], [name="${CSS.escape(id)}"]`);
        if (target) target.scrollIntoView({ block: 'start' });
    });

    host = document.createElement('dog-reader');
    pin(host, { position: 'fixed', inset: '0', 'z-index': '2147483647', display: 'block' });
    root = host.attachShadow({ mode: 'open' }); // open: the page script still sees link clicks
    root.adoptedStyleSheets = styles();
    root.append(wrap);
    apply();

    savedOverflow = document.documentElement.style.overflow;
    document.documentElement.style.overflow = 'hidden';
    document.documentElement.append(host);

    keyHandler = (e) => {
        if (e.key !== 'Escape' || e.ctrlKey || e.altKey || e.metaKey) return;
        e.preventDefault();
        e.stopImmediatePropagation();
        if (!panel.hidden) togglePanel(false);
        else close(true);
    };
    window.addEventListener('keydown', keyHandler, true);
    scroller.focus({ preventScroll: true });
}

function close(notify) {
    if (!host) return;
    window.removeEventListener('keydown', keyHandler, true);
    host.remove();
    document.documentElement.style.overflow = savedOverflow || '';
    host = root = wrap = panel = scroller = progress = keyHandler = null;
    if (notify) post({ type: 'reader', open: false });
}

function toast(text) {
    const t = document.createElement('dog-reader-toast');
    pin(t, {});
    const r = t.attachShadow({ mode: 'closed' });
    r.adoptedStyleSheets = styles();
    r.append(el('div', { class: 'toast', role: 'status', text }));
    document.documentElement.append(t);
    setTimeout(() => t.remove(), 2800);
}

return {
    isOpen: () => host !== null,

    /** Opens or closes the reading view. Returns "opened", "closed" or "failed". */
    toggle(config) {
        cfg = config;
        if (host) { close(false); return 'closed'; }
        let article = null;
        try { article = parse(); } catch (e) { article = null; }
        if (!article) {
            toast('Não encontrei um texto para ler nesta página.');
            return 'failed';
        }
        open(article);
        return 'opened';
    },

    close() { close(false); return 'closed'; },

    /** New colors or choices from the browser (theme changed, another window changed the settings). */
    update(config) { cfg = config; apply(); return host ? 'opened' : 'closed'; },
};
