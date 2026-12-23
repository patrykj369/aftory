// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//! The Rust lab application (PSCP-110): a web server in one file, with a library and the collector in it.

use std::io::{BufRead, BufReader, Write};
use std::net::{TcpListener, TcpStream};
use std::time::Duration;

fn setting(name: &str) -> String {
    std::env::var(name).unwrap_or_default()
}

fn answer(mut client: TcpStream) -> std::io::Result<()> {
    let request_line = regex::Regex::new(r"^GET (/\S*) HTTP/1\.[01]\r?\n$").expect("a valid pattern");
    let mut line = String::new();
    let mut reader = BufReader::new(client.try_clone()?);
    reader.read_line(&mut line)?;
    // The rest of the request, so that closing the connection does not reset it.
    while line.len() > 2 && reader.read_line(&mut String::new())? > 2 {}
    let status = if request_line.is_match(&line) { "200 OK" } else { "400 Bad Request" };
    // Set by lab/lab.sh.
    let body = format!("Lab app {} {}, library {}, process {}\n", env!("LAB_LABEL"), env!("LAB_VARIANT"), env!("LAB_LIBRARY"), std::process::id());
    write!(client, "HTTP/1.1 {status}\r\nContent-Type: text/plain\r\nConnection: close\r\nContent-Length: {}\r\n\r\n{body}", body.len())
}

fn main() -> std::io::Result<()> {
    // For the step in which the file is replaced before the collector looks.
    std::thread::sleep(Duration::from_millis(setting("LAB_LATE").parse().unwrap_or(0)));
    aftory_collector::start(aftory_collector::Options {
        enabled: true,
        endpoint: setting("LAB_AFTORY"),
        installation_external_id: setting("LAB_INSTALLATION_ID"),
        node_external_id: setting("LAB_NODE_ID"),
        heartbeat_interval: Some(Duration::from_secs(10)),
        ..Default::default()
    });
    // A thread for each connection: one that says nothing must not hold the others.
    for client in TcpListener::bind(format!("127.0.0.1:{}", setting("LAB_PORT")))?.incoming() {
        let client = client?;
        std::thread::spawn(move || answer(client));
    }
    Ok(())
}
