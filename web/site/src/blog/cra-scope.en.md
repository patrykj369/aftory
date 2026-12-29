---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: does-the-cra-apply-saas-on-premise-custom-software
title: Does the CRA apply to SaaS, on-premise and custom software?
description: When the Cyber Resilience Act covers your software: installed programs, SaaS, custom work and versions sold before December 2027. With a table and sources.
date: 2026-12-29
figure: sides
---
If the customer gets a program from you and runs it on their side, the Cyber Resilience Act (CRA) most likely applies to it. If they only open your application in a browser, it usually does not. The price does not matter, and neither does selling only to companies.

| How the customer gets the software | Does the CRA apply |
|---|---|
| Installer, package, container image or mobile app that the customer runs | Yes |
| Program at the customer that needs a service on your server | Yes, to the program and to that service |
| Application used only through a browser | Usually not |
| Program written for one customer | It depends on the contract. It is safer to assume yes |
| Tool you wrote for your own company | No, as long as you do not supply it to anybody |

![sides]

## Software installed at the customer

The regulation covers "products with digital elements", which includes software sold on its own. Two conditions matter. The product is supplied on the EU market in the course of a commercial activity, paid or free ([art. 3](https://www.springlex.eu/en/packages/cra/cra-regulation/article-3/)). And its normal use includes a connection to a device or a network, also an indirect one ([art. 2](https://www.springlex.eu/en/packages/cra/cra-regulation/article-2/)). Today it is hard to find business software without such a connection.

There is no exemption for B2B, for small companies or for software that runs in a closed network. Some sectors with rules of their own are left out, such as medical devices, vehicles and aviation, and so are products made only for defence.

The maker is whoever puts the product on the market under its own name or trademark. If a subcontractor writes the code and you sell it as yours, the duties are yours.

## SaaS and web applications

The Commission's guidance from July 2026 says that software which runs remotely and which users only access is not a CRA product for that reason alone ([summary by Hogan Lovells](https://www.hlc.com/en/publications/eu-cyber-resilience-act-european-commission-publishes-final-cra-guidance)). A typical application opened in a browser stays outside.

It changes when you give the customer something to install: a desktop client, a mobile app, an agent, a plug-in. That part is a product. Your server joins it if two things are true: the installed part cannot perform one of its functions without the server, and you wrote the server software or had it written for you. The regulation calls this remote data processing.

A ready-made service from another company, such as file storage in the cloud, does not become part of your product. You still have to consider it in your risk assessment.

Being outside the CRA does not mean having no duties. Cloud services from medium and large companies fall under the NIS 2 directive, and the CRA itself points to it ([recital 12](https://prighter.com/resources/laws/cyber-resilience-act/recitals/recital-12)).

## Software written for one customer

This is the least clear case. The regulation has no exemption for custom software, but it does have two exceptions. If the product is tailor-made for a particular business customer and both sides agree so in the contract, security updates may be paid for, and the default configuration may differ from "secure by default" ([annex I](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-1/), [recital 64](https://prighter.com/resources/laws/cyber-resilience-act/recitals/recital-64)). The other duties stay.

Whether the contractor is always the maker is disputed. A [Polish study on public procurement](https://www.gov.pl/attachment/74407f89-f073-470a-9811-ffc4e7b3fa2e) from September 2026 describes two views. In the first, the contractor supplies software commercially, so it is the maker. In the second, nobody is, because the customer buys all rights and nobody offers the program under the contractor's name. Until this is settled, write in the contract who handles vulnerabilities, for how long and at whose cost.

A standard product with a few changes for a customer is still a standard product.

## Versions sold before December 2027

The regulation applies in full from 11 December 2027. Products placed on the market earlier come under it only after a substantial modification ([art. 69](https://www.springlex.eu/en/packages/cra/cra-regulation/article-69/)). For software that date is the day the version was first offered, not the day a particular customer bought it. According to the guidance a security fix usually is not one, while a new function that changes the intended purpose usually is.

Reporting is the exception. Since 11 September 2026 makers have to report exploited vulnerabilities and severe incidents, also in old products. The deadlines are in a [separate article](cra-reporting-24-hours-72-hours-14-days.html).

## What to do if it applies

The longest list is in [article 13](https://www.springlex.eu/en/packages/cra/cra-regulation/article-13/) and annex I. For a small software company these take the most time:

- a risk assessment of the product, kept up to date;
- an SBOM and a way to handle vulnerabilities in the components you ship;
- security updates for the whole support period, which is at least five years unless the product is expected to be used for less;
- the end date of support, with month and year, given at the time of purchase;
- a contact for reporting vulnerabilities and a published disclosure policy;
- technical documentation, an EU declaration of conformity and the CE marking.

## Five questions to start with

1. Which of our products does a customer run on their own computer, server or phone?
2. Which of them stop working, even partly, when our server is off?
3. Under whose name are they sold?
4. Which of them will get new functions after 11 December 2027?
5. Who has a contract for custom software that says nothing about security updates?

Write the answers down product by product, with a short reason. One company can have products on both sides of the line.

## What Aftory does here

Aftory does not decide whether the CRA applies to you. It helps with the part that comes after release: it keeps every release with its SBOM and support dates, watches for new vulnerabilities in the components, and shows which installations at customers still need the fix.

This text describes the regulation as of December 2026 and is not legal advice.
