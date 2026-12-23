// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! Compiles the parts of the library in C that find out what runs. Its delivery over libcurl is left out: src/http.rs
//! takes that place.

fn main() {
    println!("cargo::rerun-if-changed=native/src");
    println!("cargo::rerun-if-changed=native/include");
    println!("cargo::rerun-if-changed=native/tools/manifest.c");
    println!("cargo::rerun-if-changed=src/bridge.c");
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() != Ok("linux") {
        return;
    }
    let parts = ["artifacts", "collector", "files", "process", "settings", "sha256", "system", "text"];
    cc::Build::new()
        .std("gnu11")
        .flag("-Werror=implicit-function-declaration")
        .include("native/include")
        .include("native/src")
        .define("AFTORY_LANGUAGE", "\"rust\"")
        .define("AFTORY_MANIFEST_TOOL", "\"aftory-rust-manifest\"")
        .define("AFTORY_MANIFEST_MAIN", "aftory_manifest_main")
        .flag("-fvisibility=hidden")
        .files(parts.map(|part| format!("native/src/{part}.c")))
        .file("native/tools/manifest.c")
        .file("src/bridge.c")
        .compile("aftory_collector");
}
