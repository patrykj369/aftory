// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! What the conformance kit does not ask for (docs/90 §7). One collector for each process, so the tests start themselves
//! again as an application: AFTORY_TEST names what it does.
#![cfg(target_os = "linux")]

use aftory_collector::{start, status, stop, Level, Options};
use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
use std::process::{Command, Output};
use std::sync::{Mutex, Once};
use std::time::{Duration, Instant};

static LINES: Mutex<Vec<String>> = Mutex::new(Vec::new());

fn keep(level: Level, message: &str) {
    LINES.lock().unwrap().push(format!("{level:?} {message}"));
}

fn mistake(_: Level, _: &str) {
    panic!("a mistake in the application");
}

/// Everything that any crate logs, as an application with a verbose logger has it.
struct Verbose;

impl log::Log for Verbose {
    fn enabled(&self, _: &log::Metadata) -> bool {
        true
    }
    fn log(&self, record: &log::Record) {
        println!("LOG {} {}", record.target(), record.args());
    }
    fn flush(&self) {}
}

fn options() -> Options {
    let endpoint = std::env::var("ENDPOINT").unwrap_or_default();
    Options { enabled: true, endpoint, installation_external_id: "test".into(), node_external_id: "n1".into(), log: Some(keep), ..Default::default() }
}

fn until(what: &str, check: impl Fn() -> bool) {
    let end = Instant::now() + Duration::from_secs(10);
    while !check() {
        assert!(Instant::now() < end, "waited for {what}: {:?} {:?}", status(), LINES.lock().unwrap());
        std::thread::sleep(Duration::from_millis(10));
    }
}

/// Runs this test alone in another process, where it is the application.
fn application(test: &str, endpoint: &str) -> Output {
    let folder = std::env::temp_dir().join(format!("aftory-rust-{}-{test}", std::process::id()));
    std::fs::create_dir_all(&folder).unwrap();
    let output = Command::new(std::env::current_exe().unwrap())
        .args([test, "--exact", "--nocapture"])
        .envs([("AFTORY_TEST", test), ("ENDPOINT", endpoint), ("AFTORY_COLLECTOR_TOKEN", "test-token"), ("TMPDIR", folder.to_str().unwrap())])
        .output()
        .unwrap();
    std::fs::remove_dir_all(folder).unwrap();
    assert!(output.status.success(), "{}{}", String::from_utf8_lossy(&output.stdout), String::from_utf8_lossy(&output.stderr));
    output
}

fn is_application(test: &str) -> bool {
    static QUIET: Once = Once::new();
    let mine = std::env::var("AFTORY_TEST").as_deref() == Ok(test);
    if mine {
        QUIET.call_once(|| {
            log::set_logger(&Verbose).unwrap();
            log::set_max_level(log::LevelFilter::Trace);
        });
    }
    mine
}

fn request(stream: &mut TcpStream) -> String {
    let mut text = Vec::new();
    let mut chunk = [0; 4096];
    loop {
        let n = stream.read(&mut chunk).unwrap();
        text.extend_from_slice(&chunk[..n]);
        let all = String::from_utf8_lossy(&text);
        let Some((head, body)) = all.split_once("\r\n\r\n") else { continue };
        let length = head.lines().find_map(|l| l.to_ascii_lowercase().strip_prefix("content-length: ").and_then(|v| v.parse::<usize>().ok()));
        if n == 0 || length.is_some_and(|l| body.len() >= l) {
            return all.into_owned();
        }
    }
}

fn aftory(answer: &'static str) -> (String, std::thread::JoinHandle<String>) {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let address = format!("http://{}", listener.local_addr().unwrap());
    (
        address,
        std::thread::spawn(move || {
            let (mut stream, _) = listener.accept().unwrap();
            let got = request(&mut stream);
            stream.write_all(answer.as_bytes()).unwrap();
            got
        }),
    )
}

const ACCEPTED: &str = "HTTP/1.1 202 Accepted\r\nContent-Length: 25\r\nConnection: close\r\n\r\n{\"validation\":\"accepted\"}";

#[test]
fn without_a_directory_the_release_is_the_executable() {
    const NAME: &str = "without_a_directory_the_release_is_the_executable";
    if is_application(NAME) {
        assert!(start(options()));
        assert!(start(Options::default()), "another start while it runs changes nothing");
        until("the delivery", || status().last_delivered_at.is_some());
        stop();
        assert_eq!((status().enabled, status().disabled_reason), (false, Some("not_enabled")));
        println!("STATUS {:?} {:?}", status(), options());
        return;
    }
    let (address, sent) = aftory(ACCEPTED);
    let output = application(NAME, &address);
    let sent = sent.join().unwrap();
    let name = std::env::current_exe().unwrap().file_name().unwrap().to_str().unwrap().to_owned();
    assert_eq!(sent.matches("\"name\":").count(), 1, "{sent}");
    assert!(sent.contains(&format!("\"name\":\"{name}\"")) && sent.contains("\"runtime\":\"rust linux "), "{sent}");
    assert!(sent.contains("\"diskChangedSinceStartup\":false") && !sent.contains("\"digest\":null"), "{sent}");
    assert!(sent.to_ascii_lowercase().contains("authorization: bearer test-token"));
    let printed = String::from_utf8_lossy(&output.stdout);
    assert!(printed.contains("LOG ureq"), "the check below looks at something");
    assert!(!printed.contains("test-token"), "the token is in the logs of the application:\n{printed}");
}

#[test]
fn stop_does_not_wait_for_aftory() {
    const NAME: &str = "stop_does_not_wait_for_aftory";
    if is_application(NAME) {
        start(options());
        until("the observation", || status().queued == 1);
        std::thread::sleep(Duration::from_millis(300));
        let from = Instant::now();
        stop();
        assert!(from.elapsed() < Duration::from_secs(1), "it took {:?}", from.elapsed());
        return;
    }
    // It accepts the connection, because the system does, and never answers.
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    application(NAME, &format!("http://{}", listener.local_addr().unwrap()));
}

#[test]
fn a_mistake_in_the_log_function_does_not_end_the_application() {
    const NAME: &str = "a_mistake_in_the_log_function_does_not_end_the_application";
    if is_application(NAME) {
        start(Options { log: Some(mistake), ..options() });
        until("the failure", || status().last_failure == Some("unreachable"));
        return;
    }
    application(NAME, "http://127.0.0.1:9");
}

#[test]
fn settings_that_c_would_take_for_the_default() {
    const NAME: &str = "settings_that_c_would_take_for_the_default";
    if is_application(NAME) {
        let refused = |change: fn(&mut Options)| {
            let mut o = options();
            change(&mut o);
            assert!(!start(o));
            status().disabled_reason.unwrap()
        };
        assert_eq!(refused(|o| o.heartbeat_interval = Some(Duration::from_millis(900))), "heartbeat_invalid");
        assert_eq!(refused(|o| o.max_queued_events = Some(0)), "setting_invalid");
        assert_eq!(refused(|o| o.request_timeout = Some(Duration::MAX)), "setting_invalid");
        assert_eq!(refused(|o| o.installation_external_id = "a\0b".into()), "identity_invalid");
        assert_eq!(refused(|o| o.application_directory = Some("".into())), "setting_invalid");
        assert_eq!(refused(|o| o.enabled = false), "not_enabled");
        assert!(LINES.lock().unwrap().contains(&"Warning off (identity_invalid)".into()));
        return;
    }
    application(NAME, "https://aftory.example");
}
