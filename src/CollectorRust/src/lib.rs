// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! The Aftory Collector SDK for Rust (PSCP-110, docs/90).
//!
//! ```no_run
//! aftory_collector::start(aftory_collector::Options {
//!     enabled: true,
//!     endpoint: "https://aftory.customer.example".into(),
//!     installation_external_id: "hospital-north-prod".into(),
//!     ..Default::default()
//! });
//! ```
//!
//! It observes its own process at start-up and on a heartbeat and pushes each observation to the operator's Aftory. It
//! opens no port, works on a thread of its own, and nothing it does can block or fail the application. What runs is found
//! out by the library in C (docs/88), which is compiled into this crate.

use std::path::PathBuf;
use std::time::{Duration, SystemTime};

#[cfg(target_os = "linux")]
mod http;
#[cfg(target_os = "linux")]
#[path = "linux.rs"]
mod system;
#[cfg(not(target_os = "linux"))]
#[path = "unsupported.rs"]
mod system;

/// What an administrator of Aftory has to allow in the evidence policy; the same as for C and C++.
pub const METHOD: &str = "collector-sdk-native-v1";

/// The level of a log message.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Level {
    Info,
    Warning,
}

/// The settings. An empty text and `None` mean the default.
#[derive(Clone, Debug, Default)]
pub struct Options {
    /// Nothing is sent without it. `AFTORY_COLLECTOR_DISABLED=true` on the machine wins over it.
    pub enabled: bool,
    /// Address of the customer's Aftory: https, or http to this machine. The token comes from `AFTORY_COLLECTOR_TOKEN` only.
    pub endpoint: String,
    /// Required.
    pub installation_external_id: String,
    /// Default: the name of the machine, in lower case.
    pub node_external_id: String,
    /// Only a claim; Aftory never recognises a release by it.
    pub claimed_release_external_id: String,
    /// The directory that ships, when there is more in it than the executable: shared libraries, plug-ins or other
    /// programs. By default the release is the running executable alone.
    pub application_directory: Option<PathBuf>,
    /// Time between observations, 10 s to 24 h in whole seconds. Default 15 min.
    pub heartbeat_interval: Option<Duration>,
    /// Default 10.
    pub max_queued_events: Option<u32>,
    /// In whole seconds. Default 10 s.
    pub request_timeout: Option<Duration>,
    /// In whole seconds. Default 5 min.
    pub max_retry_delay: Option<Duration>,
    /// Gets the messages, which hold neither the token nor a path. Called on the collector's thread, or in [`start`].
    /// Default: warnings go to standard error.
    pub log: Option<fn(Level, &str)>,
}

/// What the collector did last, for the application's own health page.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Status {
    pub enabled: bool,
    pub disabled_reason: Option<&'static str>,
    pub last_observed_at: Option<SystemTime>,
    pub last_delivered_at: Option<SystemTime>,
    pub last_failure: Option<&'static str>,
    pub last_failure_at: Option<SystemTime>,
    pub consecutive_failures: u32,
    pub queued: u32,
    pub dropped: u32,
    /// Another process of this application runs the same code and reports it.
    pub standby: bool,
}

/// Starts the collector of this process and returns whether it is on; [`status`] says why it is not. While it is on,
/// another call changes nothing. In a program that forks, call it afterwards: threads do not survive `fork()`.
pub fn start(options: Options) -> bool {
    system::start(options)
}

/// The status of this moment.
pub fn status() -> Status {
    system::status()
}

/// Ends the reports of this process. Not needed at exit.
pub fn stop() {
    system::stop()
}

/// The tool that writes the manifest of a release, for src/bin/aftory-rust-manifest.rs.
#[doc(hidden)]
pub fn manifest(arguments: impl Iterator<Item = std::ffi::OsString>) -> i32 {
    system::manifest(arguments)
}
