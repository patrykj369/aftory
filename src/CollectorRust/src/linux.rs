// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! The interface of the library in C (native/include/aftory_collector.h).

use crate::{Level, Options, Status};
use std::ffi::{c_char, c_int, c_void, CStr, CString, OsString};
use std::os::unix::ffi::OsStringExt;
use std::panic::catch_unwind;
use std::ptr;
use std::time::{Duration, SystemTime};

#[repr(C)]
struct RawOptions {
    size: usize,
    enabled: c_int,
    endpoint: *const c_char,
    installation_external_id: *const c_char,
    node_external_id: *const c_char,
    claimed_release_external_id: *const c_char,
    application_directory: *const c_char,
    heartbeat_interval: c_int,
    max_queued_events: c_int,
    request_timeout: c_int,
    max_retry_delay: c_int,
    log: Option<extern "C" fn(c_int, *const c_char, *mut c_void)>,
    log_context: *mut c_void,
}

#[repr(C)]
struct RawStatus {
    enabled: c_int,
    disabled_reason: *const c_char,
    last_observed_at: i64,
    last_delivered_at: i64,
    last_failure: *const c_char,
    last_failure_at: i64,
    consecutive_failures: c_int,
    queued: c_int,
    dropped: c_int,
    standby: c_int,
}

extern "C" {
    fn aftory_collector_start(options: *const RawOptions) -> c_int;
    fn aftory_collector_status(status: *mut RawStatus);
    fn aftory_collector_stop();
    fn aftory_manifest_main(count: c_int, arguments: *mut *mut c_char) -> c_int;
}

/// A panic must not leave the application's log function: here it would end the process.
extern "C" fn on_log(level: c_int, message: *const c_char, context: *mut c_void) {
    // SAFETY: `context` is the function that start() put there, and the message is a text that lives until this returns.
    let (log, message) = unsafe { (std::mem::transmute::<*mut c_void, fn(Level, &str)>(context), CStr::from_ptr(message).to_string_lossy()) };
    let _ = catch_unwind(|| log(if level == 0 { Level::Info } else { Level::Warning }, &message));
}

/// A text with a zero in it is not valid for any setting, and an empty one means the default.
fn text(value: &str) -> CString {
    CString::new(value).unwrap_or_else(|_| c"\x01".into())
}

fn given(value: &CString) -> *const c_char {
    if value.is_empty() {
        ptr::null()
    } else {
        value.as_ptr()
    }
}

/// Zero means the default in C, so a duration that is too short must not become one.
fn seconds(value: Option<Duration>) -> c_int {
    value.map_or(0, |v| if v.as_secs() == 0 { -1 } else { c_int::try_from(v.as_secs()).unwrap_or(c_int::MAX) })
}

pub fn start(options: Options) -> bool {
    let [endpoint, installation, node, claimed] =
        [&options.endpoint, &options.installation_external_id, &options.node_external_id, &options.claimed_release_external_id].map(|value| text(value));
    let directory = options.application_directory.map(|path| CString::new(path.into_os_string().into_vec()).unwrap_or_default());
    let raw = RawOptions {
        size: size_of::<RawOptions>(),
        enabled: options.enabled.into(),
        endpoint: given(&endpoint),
        installation_external_id: given(&installation),
        node_external_id: given(&node),
        claimed_release_external_id: given(&claimed),
        application_directory: directory.as_ref().map_or(ptr::null(), |path| path.as_ptr()),
        heartbeat_interval: seconds(options.heartbeat_interval),
        max_queued_events: options.max_queued_events.map_or(0, |n| if n == 0 { -1 } else { c_int::try_from(n).unwrap_or(c_int::MAX) }),
        request_timeout: seconds(options.request_timeout),
        max_retry_delay: seconds(options.max_retry_delay),
        log: options.log.map(|_| on_log as _),
        log_context: options.log.map_or(ptr::null_mut(), |log| log as *mut c_void),
    };
    // SAFETY: the library copies every text before it returns.
    unsafe { aftory_collector_start(&raw) != 0 }
}

fn constant(value: *const c_char) -> Option<&'static str> {
    // SAFETY: the header promises a constant text or NULL.
    if value.is_null() {
        None
    } else {
        unsafe { CStr::from_ptr(value) }.to_str().ok()
    }
}

fn moment(milliseconds: i64) -> Option<SystemTime> {
    u64::try_from(milliseconds).ok().filter(|ms| *ms > 0).map(|ms| SystemTime::UNIX_EPOCH + Duration::from_millis(ms))
}

pub fn status() -> Status {
    // SAFETY: the library fills in the structure; all zero is a valid one.
    let raw = unsafe {
        let mut raw = std::mem::zeroed();
        aftory_collector_status(&mut raw);
        raw
    };
    let count = |n: c_int| u32::try_from(n).unwrap_or(0);
    Status {
        enabled: raw.enabled != 0,
        disabled_reason: constant(raw.disabled_reason),
        last_observed_at: moment(raw.last_observed_at),
        last_delivered_at: moment(raw.last_delivered_at),
        last_failure: constant(raw.last_failure),
        last_failure_at: moment(raw.last_failure_at),
        consecutive_failures: count(raw.consecutive_failures),
        queued: count(raw.queued),
        dropped: count(raw.dropped),
        standby: raw.standby != 0,
    }
}

pub fn stop() {
    // SAFETY: allowed at any time, also when nothing was started.
    unsafe { aftory_collector_stop() }
}

pub fn manifest(arguments: impl Iterator<Item = OsString>) -> i32 {
    let texts: Vec<CString> = arguments.filter_map(|argument| CString::new(argument.into_vec()).ok()).collect();
    let mut raw: Vec<*mut c_char> = texts.iter().map(|argument| argument.as_ptr().cast_mut()).chain([ptr::null_mut()]).collect();
    // SAFETY: as in every program in C: the arguments, ended by NULL. It may change their order, not the texts.
    unsafe { aftory_manifest_main(texts.len() as c_int, raw.as_mut_ptr()) }
}
