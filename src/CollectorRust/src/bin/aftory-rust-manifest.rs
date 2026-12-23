// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! Writes the manifest of a release from the directory that ships (docs/90 §5).

fn main() {
    std::process::exit(aftory_collector::manifest(std::env::args_os()));
}
