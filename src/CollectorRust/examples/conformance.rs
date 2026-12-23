// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! The application that the conformance kit starts (contracts/collector): settings as arguments, then "status" and "stop"
//! on standard input.

use aftory_collector::{start, status, Options};
use std::io::{stdin, BufRead};
use std::time::{Duration, SystemTime};

/// Makes another executable of the same code: AFTORY_BUILD=other cargo build.
const BUILD: &str = match option_env!("AFTORY_BUILD") {
    Some(build) => build,
    None => "one",
};

fn word(value: Option<&str>) -> String {
    value.map_or("null".into(), |v| format!("\"{v}\""))
}

/// RFC 3339, with the date from the number of days (Howard Hinnant's civil_from_days).
fn moment(value: Option<SystemTime>) -> String {
    let Some(ms) = value.and_then(|t| t.duration_since(SystemTime::UNIX_EPOCH).ok()).map(|d| d.as_millis() as i64) else { return "null".into() };
    let (days, rest) = (ms / 86_400_000 + 719_468, ms % 86_400_000);
    let (era, day) = (days / 146_097, days % 146_097);
    let year = (day - day / 1460 + day / 36_524 - day / 146_096) / 365;
    let of_year = day - (365 * year + year / 4 - year / 100);
    let month = (5 * of_year + 2) / 153;
    let (d, m) = (of_year - (153 * month + 2) / 5 + 1, if month < 10 { month + 3 } else { month - 9 });
    let y = year + era * 400 + i64::from(m <= 2);
    format!("\"{y:04}-{m:02}-{d:02}T{:02}:{:02}:{:02}.{:03}Z\"", rest / 3_600_000, rest / 60_000 % 60, rest / 1000 % 60, rest % 1000)
}

fn main() {
    let mut o = Options::default();
    for argument in std::env::args().skip(1) {
        let (name, value) = argument.split_once('=').expect("name=value");
        let seconds = || Some(Duration::from_secs(value.parse().expect("a number")));
        match name {
            "enabled" => o.enabled = value == "true",
            "endpoint" => o.endpoint = value.into(),
            "installation" => o.installation_external_id = value.into(),
            "node" => o.node_external_id = value.into(),
            "claimed" => o.claimed_release_external_id = value.into(),
            "directory" => o.application_directory = Some(value.into()),
            "heartbeat" => o.heartbeat_interval = seconds(),
            "queue" => o.max_queued_events = value.parse().ok(),
            "timeout" => o.request_timeout = seconds(),
            "retry" => o.max_retry_delay = seconds(),
            _ => panic!("unknown setting {name}"),
        }
    }
    start(o);
    println!("{{\"ready\":{}}}", !std::hint::black_box(BUILD).is_empty());
    for line in stdin().lock().lines() {
        match line.as_deref() {
            Ok("status") => {}
            _ => break,
        }
        let s = status();
        println!(
            "{{\"status\":{{\"enabled\":{},\"disabledReason\":{},\"lastObservedAt\":{},\"lastDeliveredAt\":{},\"lastFailure\":{},\"lastFailureAt\":{},\"consecutiveFailures\":{},\"queued\":{},\"dropped\":{}}}}}",
            s.enabled, word(s.disabled_reason), moment(s.last_observed_at), moment(s.last_delivered_at), word(s.last_failure), moment(s.last_failure_at),
            s.consecutive_failures, s.queued, s.dropped
        );
    }
}
