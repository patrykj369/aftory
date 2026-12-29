---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: cra-reporting-24-hours-72-hours-14-days
title: What the CRA wants reported in 24 hours, 72 hours and 14 days
description: Since 11 September 2026 software makers in the EU market have to report actively exploited vulnerabilities and severe incidents. What to send, when, and what is worth preparing before the clock starts.
date: 2026-12-24
figure: clock
---
The Cyber Resilience Act applies in full from 11 December 2027, but its reporting duty did not wait. Since 11 September 2026 a maker of software sold in the EU has to report two things: a vulnerability in its product that somebody is already exploiting, and a severe incident that affects the security of the product ([art. 14](https://www.springlex.eu/en/packages/cra/cra-regulation/article-14/)).

It also covers products released years ago. The rest of the regulation reaches older products only after a substantial modification, but reporting applies to all of them ([art. 69](https://www.springlex.eu/en/packages/cra/cra-regulation/article-69/)). Which software counts as a product at all is described in [another article](does-the-cra-apply-saas-on-premise-custom-software.html).

![clock]

## An exploited vulnerability

A vulnerability counts as actively exploited when there is reliable evidence that somebody used it in a system without the owner's permission ([art. 3, point 42](https://www.springlex.eu/en/packages/cra/cra-regulation/article-3/)). A high CVSS score alone is not enough, and neither is a published exploit.

| When | What you send |
|---|---|
| 24 hours after you learned about it | Early warning, with the EU countries where the product is available, if you know them |
| 72 hours after you learned about it | Notification: the product, the nature of the vulnerability and the exploit, what you did and what users can do |
| 14 days after a fix or workaround is available | Final report: description, severity, impact, what is known about the attacker, details of the fix |

The first two deadlines run from the moment you became aware. The third runs from the fix, so an unfinished fix means an open case, not a missed deadline.

## A severe incident

The first two deadlines are the same. The final report is due one month after the 72-hour notification. An incident is severe if it can affect the protection of sensitive or important data or functions, or if it can lead to malicious code in the product or at its users. A break-in to the build server is a good example.

## Where reports go

Reports go through one website, the [Single Reporting Platform](https://www.enisa.europa.eu/news/the-cra-single-reporting-platform-is-launched) run by ENISA. They reach ENISA and the CSIRT of the country where the maker has its main establishment. In Poland that is CSIRT NASK.

Users are a separate duty. You have to tell the affected ones about the vulnerability or incident and what they can do about it. The regulation gives no number of hours here.

## What is worth having ready

Most of the first 24 hours goes into questions that could have been answered earlier:

- Which releases contain the vulnerable component? An SBOM for every release answers this in minutes.
- Which customers run those releases, and in which countries? The early warning asks for the countries.
- Who in the company decides that a case is reportable, and who replaces that person on holiday?
- Who has the account for the reporting platform?
- When exactly did you learn about it? Write down the time and the source at once, because both deadlines depend on it.

Failing to meet these duties can cost up to EUR 15 million or 2.5% of worldwide turnover. Micro and small companies are not fined for being late with the 24-hour warning, but they still have to send it ([art. 64](https://www.springlex.eu/en/packages/cra/cra-regulation/article-64/)).

## What Aftory does here

Aftory keeps the case: when you learned, what you sent and when, and how much time is left. It lists the affected releases and customers from your own records and collects material for each report. It sends nothing to ENISA or a CSIRT, and it does not decide whether a case is reportable. That stays with you.

This text describes the regulation as of December 2026 and is not legal advice.
