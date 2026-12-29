---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: how-to-write-a-security-advisory-template
title: How to write a security advisory, with a template
description: A security advisory template for software makers, ready to copy. How to give affected versions and severity, what to write before a fix exists and when to publish.
date: 2026-12-29
figure: letter
---
The fix is ready and customers have to be told. The person who opens your message is an administrator with twenty other suppliers. They want to know whether it concerns them, how serious it is and what to do. If they have to read to the end to find out, many will put it off.

![letter]

## Template to copy

The product and the vulnerability are invented. The order of the fields matters more than the wording.

```text
Orders: users can read invoices of other companies
ACME-SA-2026-003, published 29 December 2026

WHAT TO DO
Update to 4.2.1 or 4.1.9.
If you cannot update today, turn off invoice export: Settings > Modules > Export.

AFFECTED
Orders 4.2.0
Orders 4.0.0 to 4.1.8
Not affected: 3.x, Orders Cloud

SEVERITY
Medium, CVSS 3.1: 6.5
CVSS:3.1/AV:N/AC:L/PR:L/UI:N/S:U/C:H/I:N/A:N
We know of no attacks that use this vulnerability.

WHAT HAPPENS
A signed-in user can change the number in the export address and download an invoice of another company. Invoices cannot be changed or deleted this way.

HOW TO CHECK
Help > About shows the version. In the export log, look for one user downloading invoices of many companies.

IDENTIFIERS
CVE-2026-XXXXX, CWE-639

THANKS
Reported by Anna Example.

CONTACT
security@acme.example

HISTORY
29 December 2026: first version
```

It follows the fields that [CERT/CC](https://certcc.github.io/CERT-Guide-to-CVD/reference/simple_advisory) suggests, but moves the action to the top, because your customer has a server to update.

## Affected versions

This is the part customers use most, so it must leave no doubt.

- Give both ends of the range. "Before 4.2.1" does not say whether version 3 is affected.
- If you maintain several branches, give a fixed version for each. A customer on 4.1 may not be able to move to 4.2 this week.
- Write which versions are **not** affected. The curl project has a [separate line](https://curl.se/dev/advisory.html) for it in every advisory, and it saves many questions.
- If a branch will get no fix, say so directly.

If you published two builds with the same number and only one has the fix, give the checksum or the build number. Otherwise the customer sees 4.2.1 and thinks the matter is closed.

## Severity

Give the CVSS score together with the vector, the long string of letters. It lets the customer see where the number came from and count it again for their own network. The [FIRST calculator](https://www.first.org/cvss/calculator/3.1) does it for you.

Add one sentence in plain words: who can use the vulnerability and what they gain. "A signed-in user can read other companies' invoices" says more than 6.5. Say also whether you know of any attacks. If you do, the CRA gives you [24 hours for the first report](cra-reporting-24-hours-72-hours-14-days.html).

## When there is no fix yet

You can write before the fix if customers are able to protect themselves, for example by turning off a module or closing a port. Say what the workaround breaks and when you will write again. If you have nothing they can do, a public description helps mostly the attacker. The exception is a vulnerability that is already being used or widely known. Customers should then hear about it from you.

## Who hears first and when to publish

Write directly to the affected customers, then publish the same text on your website. An advisory that is only on the website will be missed by most of them.

The CRA requires the maker to publish information about a vulnerability once the fix is available: a description, the affected product, the impact, the severity and what to do. In justified cases you may wait until users have had a chance to install the fix. Updates must come with a message about what the user should do ([annex I, part II](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-1/)). These duties apply from 11 December 2027.

You do not need a CVE number to send an advisory, but scanners find vulnerabilities by it. A maker from Poland that cannot assign numbers itself can ask [CERT Polska](https://cert.pl/en/cvd) for help.

## Before you send

1. Can the reader tell from the first screen whether to act today?
2. Did somebody who did not fix the bug read it and understand it?
3. Is the fixed version already available for download?
4. Does the text contain a customer's name, an internal address or a ready exploit?
5. Who answers the replies tomorrow morning?

When something changes, correct the same advisory and add a line to its history. A second advisory about the same vulnerability causes confusion.

Large customers may also ask for a file their tools can read. That is [CSAF](sbom-vex-csaf-what-to-give-customers.html), and it carries the same content.

## What Aftory does here

Aftory prepares a draft from what it has on record: the affected versions, the fixed version, the severity and the list of customers to be told. A person edits it, approves it and sends it by email, and each customer sees only their own installations. From an approved notice you can make a public advisory as a web page and a CSAF 2.0 file, sign it with your own key and put it on your website.
