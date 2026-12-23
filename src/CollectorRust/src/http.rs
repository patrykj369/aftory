// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! Delivery for the library in C: no redirects, no proxy, no cookies, and it ends at once when the application does.

use std::ffi::{c_char, c_int, c_long, c_void, CStr};
use std::io::Read;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{sync_channel, RecvTimeoutError};
use std::time::Duration;
use ureq::tls::{RootCerts, TlsConfig};

/// In the order of `http_outcome` in internal.h.
#[derive(Clone, Copy)]
enum Outcome {
    Answered = 0,
    Timeout = 1,
    Unreachable = 2,
    Stopped = 3,
}

struct Answer {
    status: u16,
    retry_after: Option<u32>,
    body: Vec<u8>,
}

fn post(url: &str, token: &str, timeout: Duration, event: &[u8]) -> Result<Answer, ureq::Error> {
    let agent: ureq::Agent = ureq::Agent::config_builder()
        .timeout_global(Some(timeout))
        // Otherwise one is taken from the environment, and the token would pass through it.
        .proxy(None)
        .max_redirects(0)
        .max_redirects_will_error(false)
        .http_status_as_error(false)
        .max_idle_connections(0)
        .user_agent(concat!("aftory-collector-rust/", env!("CARGO_PKG_VERSION_MAJOR"), ".", env!("CARGO_PKG_VERSION_MINOR")))
        .tls_config(TlsConfig::builder().root_certs(RootCerts::PlatformVerifier).build())
        .build()
        .into();
    let mut response = agent.post(url).header("Content-Type", "application/json").header("Authorization", format!("Bearer {token}")).send(event)?;
    let retry_after = response.headers().get("retry-after").and_then(|value| value.to_str().ok()?.trim().parse().ok());
    let mut body = Vec::new();
    // An answer whose body is cut off or late still has its status.
    let _ = response.body_mut().as_reader().take(64 * 1024).read_to_end(&mut body);
    Ok(Answer { status: response.status().as_u16(), retry_after, body })
}

/// Without the address, which some of the messages of the library have in them.
fn describe(error: &ureq::Error) -> &'static CStr {
    match error {
        ureq::Error::HostNotFound => c"its name could not be resolved",
        ureq::Error::Tls(_) | ureq::Error::Rustls(_) => c"its certificate is not trusted, or TLS failed",
        ureq::Error::ConnectionFailed => c"the connection failed",
        // rustls tells of a certificate through the connection.
        ureq::Error::Io(e) if e.get_ref().is_some_and(|inner| inner.to_string().contains("certificate")) => c"its certificate is not trusted, or TLS failed",
        ureq::Error::Io(_) => c"the connection failed",
        _ => c"the request failed",
    }
}

/// # Safety
/// Called by src/bridge.c only, with valid texts and places that live until it returns.
#[no_mangle]
unsafe extern "C" fn aftory_rust_post(
    url: *const c_char,
    token: *const c_char,
    timeout_seconds: u32,
    event: *const c_char,
    length: usize,
    stop: *const AtomicBool,
    status: *mut c_int,
    retry_after: *mut c_long,
    problem: *mut *const c_char,
    keep: extern "C" fn(*mut c_void, *const c_char, usize),
    context: *mut c_void,
) -> c_int {
    let send = || {
        let (url, token) = (CStr::from_ptr(url).to_string_lossy().into_owned(), CStr::from_ptr(token).to_string_lossy().into_owned());
        let event = std::slice::from_raw_parts(event.cast::<u8>(), length).to_vec();
        let (sender, receiver) = sync_channel(1);
        // On a thread of its own, because nothing can interrupt a connection that hangs; the end of the application leaves it behind.
        let request = std::thread::Builder::new().name("aftory".into()).spawn(move || {
            let _ = sender.send(post(&url, &token, Duration::from_secs(timeout_seconds.into()), &event));
        });
        if request.is_err() {
            return Err((Outcome::Unreachable, c"no thread could be started"));
        }
        loop {
            match receiver.recv_timeout(Duration::from_millis(50)) {
                Ok(Ok(answer)) => return Ok(answer),
                Ok(Err(ureq::Error::Timeout(_))) => return Err((Outcome::Timeout, c"")),
                Ok(Err(error)) => return Err((Outcome::Unreachable, describe(&error))),
                Err(RecvTimeoutError::Timeout) if (*stop).load(Ordering::Relaxed) => return Err((Outcome::Stopped, c"")),
                Err(RecvTimeoutError::Timeout) => {}
                Err(RecvTimeoutError::Disconnected) => return Err((Outcome::Unreachable, c"the request failed")),
            }
        }
    };
    match catch_unwind(AssertUnwindSafe(send)) {
        Ok(Ok(answer)) => {
            *status = answer.status.into();
            *retry_after = answer.retry_after.map_or(-1, |seconds| seconds.min(i32::MAX as u32) as c_long);
            keep(context, answer.body.as_ptr().cast(), answer.body.len());
            Outcome::Answered as c_int
        }
        Ok(Err((outcome, why))) => {
            *problem = why.as_ptr();
            outcome as c_int
        }
        Err(_) => {
            *problem = c"the request failed".as_ptr();
            Outcome::Unreachable as c_int
        }
    }
}
