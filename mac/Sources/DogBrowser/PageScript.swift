import Foundation

/// Injected into every page (WKUserScript at document start). The Mac counterpart of the
/// Windows page-script.js: link clicks become pages in the Farejadas tree, decided by the
/// app's NavigationRouter. Element hiding is done by WebKit's content blocker instead.
enum PageScript {
    static func source(linksInPlace: [String]) -> String {
        let domains = (try? JSONSerialization.data(withJSONObject: linksInPlace)).map { String(decoding: $0, as: UTF8.self) } ?? "[]"
        return template.replacingOccurrences(of: "__DOG_LINKS_IN_PLACE__", with: domains)
    }

    /// YouTube in H.264 ("vídeo do YouTube em H.264", on by default): the page is told that VP9
    /// and AV1 do not play, so YouTube sends H.264, which every Mac decodes in hardware. With VP9
    /// or AV1 in a WKWebView, dragging the progress bar to a part not yet loaded left the old
    /// picture on screen while the sound jumped ahead. Like the h264ify extension. Runs in every
    /// frame (embedded players too), only on YouTube's own hosts. Cost: YouTube stops at 1080p.
    static let youtubeH264 = #"""
    (() => {
        'use strict';
        const host = location.hostname;
        const onYouTube = /(^|\.)(youtube\.com|youtube-nocookie\.com)$/i.test(host);
        if (!onYouTube || window.__dogH264) return;
        window.__dogH264 = true;
        const blocked = /vp0?8|vp0?9|av0?1/i;
        const wrap = (owner, name) => {
            if (!owner || typeof owner[name] !== 'function') return;
            const original = owner[name];
            owner[name] = function (type) {
                if (typeof type === 'string' && blocked.test(type)) return false;
                return original.apply(this, arguments);
            };
        };
        wrap(window.MediaSource, 'isTypeSupported');
        wrap(window.ManagedMediaSource, 'isTypeSupported');
        wrap(window.WebKitMediaSource, 'isTypeSupported');
        if (window.HTMLMediaElement) {
            const canPlay = HTMLMediaElement.prototype.canPlayType;
            HTMLMediaElement.prototype.canPlayType = function (type) {
                if (typeof type === 'string' && blocked.test(type)) return '';
                return canPlay.apply(this, arguments);
            };
        }
        const caps = navigator.mediaCapabilities;
        if (caps && typeof caps.decodingInfo === 'function') {
            const decodingInfo = caps.decodingInfo.bind(caps);
            caps.decodingInfo = (config) => {
                const type = config && config.video && config.video.contentType;
                if (typeof type === 'string' && blocked.test(type)) {
                    return Promise.resolve({ supported: false, smooth: false, powerEfficient: false });
                }
                return decodingInfo(config);
            };
        }
    })();
    """#

    private static let template = #"""
    (() => {
        'use strict';
        if (window.__dogInstalled) return;
        window.__dogInstalled = true;
        const handler = window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.dog;
        if (!handler) return;
        const post = (m) => { try { handler.postMessage(m); } catch (e) { /* page is unloading */ } };
        if (window.top !== window) return;

        // ---- Links: a link opens as a new page in the tree (child of this page) ----
        // Bubble phase on window, so single-page apps that handle their own links
        // (and call preventDefault) keep working in place.
        const linksInPlace = __DOG_LINKS_IN_PLACE__;
        const host = location.hostname.replace(/^www\./, '');
        const inPlace = linksInPlace.some((d) => host === d || host.endsWith('.' + d));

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
            if (event.defaultPrevented) return;
            if (event.button !== 0 && event.button !== 1) return;
            const a = anchorOf(event);
            if (!a || a.hasAttribute('download')) return;
            const href = hrefOf(a);
            if (!/^https?:/i.test(href)) return;
            const url = new URL(href);
            const samePage = url.origin === location.origin && url.pathname === location.pathname && url.search === location.search;
            if (samePage && url.hash) return; // jump within the document
            const command = event.metaKey || event.ctrlKey || event.button === 1;
            const shift = event.shiftKey;
            const option = event.altKey;
            if (inPlace && !command && !shift) return; // web apps keep plain clicks inside the page
            event.preventDefault();
            event.stopImmediatePropagation();
            post({ type: 'link', url: href, command, shift, option });
        }

        window.addEventListener('click', onClick, false);
        window.addEventListener('auxclick', (e) => { if (e.button === 1) onClick(e); }, false);

        // ---- Favicon: WKWebView has no API for it ----
        const reportIcon = () => {
            const links = Array.from(document.querySelectorAll('link[rel~="icon"], link[rel="shortcut icon"], link[rel="apple-touch-icon"]'));
            const pick = links.find((l) => /icon/i.test(l.rel) && !/apple/i.test(l.rel)) || links[0];
            const href = pick ? pick.href : (location.origin + '/favicon.ico');
            if (/^https?:/i.test(href)) post({ type: 'favicon', url: href });
        };
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', reportIcon, { once: true });
        else reportIcon();
    })();
    """#
}
