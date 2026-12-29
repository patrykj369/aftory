---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: track-software-versions-installed-at-customers
title: How to track which software version each customer runs
description: How to keep a list of versions installed at customers that is still true after a year: what to write down, four ways to get the version and what a version number hides.
date: 2026-12-29
figure: versions
---
A vulnerability is announced in a library you ship. Somebody opens the spreadsheet with customers and finds version 4.1 next to a company that moved to 4.2 in spring, and three rows with a question mark. The next two days go into phone calls.

A program you host has one version, and you know it. A program installed at customers has as many versions as there are servers, and most changes happen without you. Below is what we would put in such a list and how to keep it true.

## What to write down

Count installations, not customers. One company can have a production, a test and a backup environment, each with a different version, and several servers in each.

| Field | Why you will need it |
|---|---|
| Customer and country | For contact. The CRA early warning also asks for the EU countries where the product is available |
| Installation and environment | The fix for production is more urgent than for the test one |
| Servers | One missed server out of four is still an open hole |
| Version and build identifier | The number alone may not be enough, see below |
| Date of the check and its source | "4.2.1 according to an email from March" is different from "4.2.1 measured yesterday" |
| Security contact at the customer | Looking for it during an incident takes the longest |

The two columns that are usually missing are the date and the source. Without them every row looks equally certain, and nobody knows which ones to ask about again.

![versions]

## Four ways to get the version

**Ask the customer.** It works everywhere and needs no code. The answer is as good as the person's knowledge, and it is true on the day it was given. Ask for a screenshot of the "About" window or the result of a command, not for a number from memory.

**Let the program report it.** Once a day the application sends its version, build identifier and start time to your address. This scales best. Tell the customer what is sent, put it in the contract, and leave out everything else, above all personal data and the contents of the database. Some customers will refuse, and some servers have no way out to the internet.

**Take a file.** For closed networks the program can write the same report to a file, which an administrator sends to you. Sign the file, so that you know which installation it came from.

**Read it on the spot.** If your people have access to the server, they can check during maintenance. Read it from the running process, because [a new file on the disk does not mean the new code is running](new-file-on-disk-old-code-running.html).

Most companies end up with a mix. That is fine, as long as the list says which row came from where.

## Why the version number is not enough

Two different builds can have the same number. Somebody rebuilt 4.2.1 with a hotfix for one customer, or built it again after a library changed. In the list they look identical, but only one of them has the fix.

- In .NET, builds made with SDK 8 or newer have the commit identifier added to `InformationalVersion` by default ([Microsoft](https://learn.microsoft.com/dotnet/core/compatibility/sdk/8.0/source-link)). It is enough to show it.
- A container image tag can be moved to another image, and the digest cannot ([Docker](https://docs.docker.com/dhi/core-concepts/digests/)). Write down the digest.
- In other technologies, write the commit and the build number into the program during the build, and keep the SHA-256 of every published file.

A small address inside the application can return all of it:

```json
{
  "product": "orders",
  "version": "4.2.1",
  "commit": "8c1f0e2",
  "startedAt": "2026-12-03T06:12:00Z"
}
```

Show it only to signed-in administrators. An exact version number is also useful to an attacker.

## How to start this week

1. List the installations from invoices and support tickets, including the ones you are not sure about.
2. Add the version, the date and the source. Leave "unknown" where nobody knows, and do not guess.
3. Start calling with the customers whose systems are reachable from the internet.
4. Add the commit and the build number to the next release.
5. Decide after how many days a row counts as out of date, for example 90, and go back to those rows every month.

The list is good when it can answer one question without a phone call: a vulnerability affects versions 4.0 to 4.2.0, so who has to be told today? The next step is the message itself, and we have a [template of a security advisory](how-to-write-a-security-advisory-template.html) for that.

## What Aftory does here

Aftory is such a list with evidence next to each row. You can add customers, installations and servers by hand or from an Excel file. A version entered by hand is marked as not confirmed. A confirmation comes from a measurement: from a small library in your application, from a signed file for servers without a connection, or, for .NET, from a tool started once on the server. Evidence expires after a time you set, so an old row stops looking certain.

If you have ten installations and one person who knows them all, a spreadsheet with a date and a source is enough.
