// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! The collector runs on Linux only so far. An application for several systems builds and works everywhere.

use crate::{Options, Status};

const WHY: &str = "platform_unsupported";

pub fn start(_: Options) -> bool {
    false
}

pub fn status() -> Status {
    Status { disabled_reason: Some(WHY), ..Default::default() }
}

pub fn stop() {}

pub fn manifest(_: impl Iterator<Item = std::ffi::OsString>) -> i32 {
    eprintln!("The collector for Rust runs on Linux only so far.");
    1
}
