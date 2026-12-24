//! C ABI for Dog Browser's native ad blocker.
//!
//! Every string crossing the boundary is UTF-8 and NUL-terminated. Strings and
//! buffers returned by this library must be released with `dog_string_free` or
//! `dog_buffer_free`; engines with `dog_engine_free`.

use std::collections::HashSet;
use std::ffi::{c_char, CStr, CString};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr;

use adblock::lists::{FilterSet, ParseOptions};
use adblock::request::Request;
use adblock::resources::{PermissionMask, Resource};
use adblock::Engine;
use serde::Serialize;

/// The request should load normally.
pub const DOG_ALLOW: i32 = 0;
/// The request should be blocked (answer with an empty response).
pub const DOG_BLOCK: i32 = 1;
/// The request should be answered with the body in `redirect_out`.
pub const DOG_REDIRECT: i32 = 2;
/// The URL could not be parsed; treat as allowed.
pub const DOG_ERROR: i32 = -1;

pub struct DogEngine {
    engine: Engine,
}

unsafe fn str_arg<'a>(p: *const c_char) -> Option<&'a str> {
    if p.is_null() {
        return None;
    }
    CStr::from_ptr(p).to_str().ok()
}

/// Runs `f`, turning a panic into `fallback`. Every entry point goes through this: a page
/// controls the URLs and class names that reach the engine, and a panic must not cross the
/// C boundary (that aborts the whole browser). Needs `panic = "unwind"` in Cargo.toml.
fn guard<T>(fallback: T, f: impl FnOnce() -> T) -> T {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(fallback)
}

fn to_c_string(s: String) -> *mut c_char {
    // Interior NULs cannot be represented; strip them rather than fail.
    let cleaned = if s.contains('\0') { s.replace('\0', "") } else { s };
    CString::new(cleaned).map(CString::into_raw).unwrap_or(ptr::null_mut())
}

/// Permission bit granted to trusted lists (uBlock Origin's own). Resources marked
/// `requiresTrust` (permission 1) can only be injected by filters from such lists.
pub const DOG_TRUSTED_PERMISSION: u8 = 1;

/// Builds an engine from filter list text (several lists may be concatenated
/// with newlines). `trusted_rules` may be null; its filters may use scriptlets
/// that require trust. Returns null on failure.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_new(rules: *const c_char, trusted_rules: *const c_char) -> *mut DogEngine {
    let Some(text) = str_arg(rules) else { return ptr::null_mut() };
    let trusted = str_arg(trusted_rules);
    catch_unwind(AssertUnwindSafe(|| {
        let mut set = FilterSet::new(false);
        set.add_filter_list(text.to_string(), ParseOptions::default());
        if let Some(t) = trusted {
            let opts = ParseOptions { permissions: PermissionMask::from_bits(DOG_TRUSTED_PERMISSION), ..ParseOptions::default() };
            set.add_filter_list(t.to_string(), opts);
        }
        Box::into_raw(Box::new(DogEngine { engine: Engine::new_with_filter_set(set) }))
    }))
    .unwrap_or(ptr::null_mut())
}

/// Restores an engine previously produced by `dog_engine_serialize`.
/// Returns null if the data is invalid or from an incompatible version.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_deserialize(data: *const u8, len: usize) -> *mut DogEngine {
    if data.is_null() {
        return ptr::null_mut();
    }
    let bytes = std::slice::from_raw_parts(data, len);
    catch_unwind(AssertUnwindSafe(|| {
        let mut engine = Engine::default();
        match engine.deserialize(bytes) {
            Ok(()) => Box::into_raw(Box::new(DogEngine { engine })),
            Err(_) => ptr::null_mut(),
        }
    }))
    .unwrap_or(ptr::null_mut())
}

/// Serializes the engine so it can be loaded at startup without recompiling
/// the lists. Free the result with `dog_buffer_free(ptr, len)`.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_serialize(e: *const DogEngine, out_len: *mut usize) -> *mut u8 {
    if e.is_null() || out_len.is_null() {
        return ptr::null_mut();
    }
    guard(ptr::null_mut(), || {
        let bytes = (*e).engine.serialize().into_boxed_slice();
        *out_len = bytes.len();
        Box::into_raw(bytes) as *mut u8
    })
}

#[no_mangle]
pub unsafe extern "C" fn dog_buffer_free(p: *mut u8, len: usize) {
    if !p.is_null() {
        drop(Box::from_raw(std::slice::from_raw_parts_mut(p, len)));
    }
}

#[no_mangle]
pub unsafe extern "C" fn dog_engine_free(e: *mut DogEngine) {
    if !e.is_null() {
        drop(Box::from_raw(e));
    }
}

#[no_mangle]
pub unsafe extern "C" fn dog_string_free(s: *mut c_char) {
    if !s.is_null() {
        drop(CString::from_raw(s));
    }
}

/// Loads uBlock Origin–compatible resources (scriptlets and redirect bodies)
/// from a JSON array in adblock-rust's `Resource` format, such as Brave's
/// `resources.json`. Returns false if the JSON is invalid.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_use_resources_json(e: *mut DogEngine, json: *const c_char) -> bool {
    if e.is_null() {
        return false;
    }
    let Some(text) = str_arg(json) else { return false };
    guard(false, || match serde_json::from_str::<Vec<Resource>>(text) {
        Ok(resources) => {
            (*e).engine.use_resources(resources);
            true
        }
        Err(_) => false,
    })
}

/// Decides one network request.
///
/// `request_type` uses adblock-rust names: document, subdocument, script,
/// stylesheet, image, media, font, xmlhttprequest, websocket, ping, other...
/// When the result is `DOG_REDIRECT`, `*redirect_out` receives a data URL that
/// must be freed with `dog_string_free`.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_check(
    e: *const DogEngine,
    url: *const c_char,
    source_url: *const c_char,
    request_type: *const c_char,
    redirect_out: *mut *mut c_char,
) -> i32 {
    if !redirect_out.is_null() {
        *redirect_out = ptr::null_mut();
    }
    if e.is_null() {
        return DOG_ERROR;
    }
    let (Some(url), Some(src), Some(kind)) = (str_arg(url), str_arg(source_url), str_arg(request_type)) else {
        return DOG_ERROR;
    };
    guard(DOG_ERROR, || {
        let Ok(request) = Request::new(url, src, kind, "GET") else { return DOG_ERROR };
        let result = (*e).engine.check_network_request(&request);
        if result.should_block() {
            if let (Some(redirect), false) = (result.redirect, redirect_out.is_null()) {
                *redirect_out = to_c_string(redirect);
                return DOG_REDIRECT;
            }
            return DOG_BLOCK;
        }
        DOG_ALLOW
    })
}

#[derive(Serialize)]
struct CosmeticJson<'a> {
    hide_selectors: Vec<&'a String>,
    procedural_actions: Vec<&'a String>,
    exceptions: Vec<&'a String>,
    injected_script: String,
    generichide: bool,
}

/// Returns, as JSON, the cosmetic resources for a page URL:
/// `{hide_selectors, procedural_actions, exceptions, injected_script, generichide}`.
/// Run `injected_script` inside a block or function: it declares names of its own.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_url_cosmetic_resources(e: *const DogEngine, url: *const c_char) -> *mut c_char {
    if e.is_null() {
        return ptr::null_mut();
    }
    let Some(url) = str_arg(url) else { return ptr::null_mut() };
    guard(ptr::null_mut(), || {
        let r = (*e).engine.url_cosmetic_resources(url);
        // uBlock Origin's scriptlets read this object, which the extension declares. Without it the first
        // scriptlet of every page throws and is lost, and the engine puts them in a random order.
        let injected_script = match r.injected_script.as_str() {
            "" => String::new(),
            code => format!("const scriptletGlobals = {{}};\n{code}"),
        };
        let json = CosmeticJson {
            hide_selectors: r.hide_selectors.iter().collect(),
            procedural_actions: r.procedural_actions.iter().collect(),
            exceptions: r.exceptions.iter().collect(),
            injected_script,
            generichide: r.generichide,
        };
        to_c_string(serde_json::to_string(&json).unwrap_or_default())
    })
}

/// Given JSON arrays of class names and ids seen on a page, plus the
/// `exceptions` from `dog_engine_url_cosmetic_resources`, returns a JSON array
/// of generic selectors to hide.
#[no_mangle]
pub unsafe extern "C" fn dog_engine_hidden_class_id_selectors(
    e: *const DogEngine,
    classes_json: *const c_char,
    ids_json: *const c_char,
    exceptions_json: *const c_char,
) -> *mut c_char {
    if e.is_null() {
        return ptr::null_mut();
    }
    let parse = |p: *const c_char| -> Vec<String> {
        str_arg(p).and_then(|s| serde_json::from_str(s).ok()).unwrap_or_default()
    };
    guard(ptr::null_mut(), || {
        let classes = parse(classes_json);
        let ids = parse(ids_json);
        let exceptions: HashSet<String> = parse(exceptions_json).into_iter().collect();
        let selectors = (*e).engine.hidden_class_id_selectors(&classes, &ids, &exceptions);
        to_c_string(serde_json::to_string(&selectors).unwrap_or_else(|_| "[]".into()))
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn c(s: &str) -> CString {
        CString::new(s).unwrap()
    }

    #[test]
    fn blocks_and_allows() {
        unsafe {
            let rules = c("||ads.example.com^\n@@||ads.example.com/ok.js\nexample.org##.banner-ad\n");
            let e = dog_engine_new(rules.as_ptr(), ptr::null());
            assert!(!e.is_null());
            let mut redirect = ptr::null_mut();
            let src = c("https://news.example.org/");
            let script = c("script");
            let bad = c("https://ads.example.com/track.js");
            let ok = c("https://ads.example.com/ok.js");
            assert_eq!(dog_engine_check(e, bad.as_ptr(), src.as_ptr(), script.as_ptr(), &mut redirect), DOG_BLOCK);
            assert_eq!(dog_engine_check(e, ok.as_ptr(), src.as_ptr(), script.as_ptr(), &mut redirect), DOG_ALLOW);

            let page = c("https://example.org/article");
            let json = dog_engine_url_cosmetic_resources(e, page.as_ptr());
            let text = CStr::from_ptr(json).to_str().unwrap().to_owned();
            dog_string_free(json);
            assert!(text.contains(".banner-ad"), "{text}");

            let mut len = 0usize;
            let buf = dog_engine_serialize(e, &mut len);
            assert!(len > 0);
            let e2 = dog_engine_deserialize(buf, len);
            dog_buffer_free(buf, len);
            assert!(!e2.is_null());
            assert_eq!(dog_engine_check(e2, bad.as_ptr(), src.as_ptr(), script.as_ptr(), &mut redirect), DOG_BLOCK);
            dog_engine_free(e2);
            dog_engine_free(e);
        }
    }

    #[test]
    fn generic_class_selectors() {
        unsafe {
            let e = dog_engine_new(c("##.sponsored-box\n").as_ptr(), ptr::null());
            let out = dog_engine_hidden_class_id_selectors(
                e,
                c("[\"sponsored-box\",\"content\"]").as_ptr(),
                c("[]").as_ptr(),
                c("[]").as_ptr(),
            );
            let text = CStr::from_ptr(out).to_str().unwrap().to_owned();
            dog_string_free(out);
            dog_engine_free(e);
            assert_eq!(text, "[\".sponsored-box\"]");
        }
    }

    #[test]
    fn trusted_scriptlets_need_trusted_list() {
        unsafe {
            // "trusted-x" requires permission 1; "plain" does not.
            let resources = c(r#"[
                {"name":"plain.js","kind":{"mime":"application/javascript"},"content":"ZnVuY3Rpb24gcGxhaW4oKSB7fQ=="},
                {"name":"trusted-x.js","kind":{"mime":"application/javascript"},"content":"ZnVuY3Rpb24gdHJ1c3RlZFgoKSB7fQ==","permission":1}
            ]"#);
            let page = c("https://example.org/");
            let read = |e: *mut DogEngine| {
                assert!(dog_engine_use_resources_json(e, resources.as_ptr()));
                let p = dog_engine_url_cosmetic_resources(e, page.as_ptr());
                let s = CStr::from_ptr(p).to_str().unwrap().to_owned();
                dog_string_free(p);
                dog_engine_free(e);
                s
            };
            let rules = c("example.org##+js(plain)\nexample.org##+js(trusted-x)\n");
            let untrusted = read(dog_engine_new(rules.as_ptr(), ptr::null()));
            assert!(untrusted.contains("plain") && !untrusted.contains("trustedX"), "{untrusted}");
            let trusted = read(dog_engine_new(c("").as_ptr(), rules.as_ptr()));
            assert!(trusted.contains("trustedX"), "{trusted}");
            assert!(trusted.contains("\"const scriptletGlobals = {};"), "{trusted}");
            let none = read(dog_engine_new(c("").as_ptr(), ptr::null()));
            assert!(!none.contains("scriptletGlobals"), "{none}");
        }
    }

    #[test]
    fn a_panic_becomes_the_fallback() {
        // With panic = "unwind", a bug in the engine returns the fallback instead of aborting.
        assert_eq!(guard(DOG_ERROR, || -> i32 { panic!("engine bug") }), DOG_ERROR);
    }

    #[test]
    fn odd_urls_do_not_crash() {
        let e = unsafe { dog_engine_new(c("||ads.example^\n##.ad\n").as_ptr(), ptr::null()) };
        let weird = ["", "http://", "https://[::1", "https://a..b/", "https://xn--/", "https://\u{fffd}.com/%",
                     "data:,x", "https://a.com/\u{0}", "https://exa mple.com/", "ftp://x/"];
        for u in weird {
            let u = CString::new(u.replace('\0', "")).unwrap();
            let mut out = ptr::null_mut();
            unsafe {
                dog_engine_check(e, u.as_ptr(), u.as_ptr(), c("script").as_ptr(), &mut out);
                let r = dog_engine_url_cosmetic_resources(e, u.as_ptr());
                dog_string_free(r);
            }
        }
        unsafe { dog_engine_free(e) };
    }

    #[test]
    fn null_safety() {
        unsafe {
            assert!(dog_engine_new(ptr::null(), ptr::null()).is_null());
            assert_eq!(dog_engine_check(ptr::null(), ptr::null(), ptr::null(), ptr::null(), ptr::null_mut()), DOG_ERROR);
            dog_engine_free(ptr::null_mut());
            dog_string_free(ptr::null_mut());
        }
    }
}
