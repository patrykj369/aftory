---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: sbom-vex-csaf-what-to-give-customers
title: SBOM, VEX and CSAF: which one does your customer need?
description: Three files that software makers are asked for more and more often. What question each one answers, what it looks like, what the CRA says about it and what order makes sense for a small team.
date: 2026-12-24
figure: papers
---
A customer's security department sends a questionnaire and asks for an SBOM. A week later their scanner finds forty CVEs in it and they ask which of them matter. After the fix they want an advisory they can import into their own tool. These are three different questions, and there is a different file for each.

![papers]

## SBOM: what is inside

A software bill of materials lists the components of one release with their versions. Two formats are in common use: [CycloneDX](https://cyclonedx.org/) and [SPDX](https://spdx.dev/).

The CRA requires the maker to have an SBOM in a commonly used, machine-readable format that covers at least the top-level dependencies ([annex I, part II](https://prighter.com/resources/laws/cyber-resilience-act/articles/annex-i)). It does not require you to publish it. If you decide to share it, you have to tell users where to find it ([annex II](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-2/)).

Two practical points:

- Make the SBOM during the build and keep one for every release. An SBOM made later from the current source describes a release nobody has.
- Tie it to the checksum of the build, not only to the version number.

## VEX: does it affect us

A vulnerable library in the SBOM does not mean a vulnerable product. The function may never be called, or the feature may be off. VEX is where the maker says so, for one vulnerability in one release. There are four possible answers: affected, not affected, fixed, under investigation. "Not affected" needs a reason ([minimum requirements, CISA](https://cisa.gov/sites/default/files/2023-04/minimum-requirements-for-vex-508c.pdf)).

VEX is not one format. It can be an [OpenVEX](https://github.com/openvex/spec) file, part of a CycloneDX document or a profile of CSAF. Ask the customer which one their scanner reads.

A person should make this statement. Customers switch off alerts because of it, so a wrong "not affected" is worse than none.

## CSAF: what should customers do

An advisory tells customers that a vulnerability exists, which versions have it, how serious it is and what to do. [CSAF 2.0](https://docs.oasis-open.org/csaf/csaf/v2.0/os/csaf-v2.0-os.html) is the OASIS standard for writing it so that a machine can read it too.

Once a fix is out, the CRA requires the maker to publish information about the vulnerability: a description, the affected products, impact, severity and how to fix it. It does not name a format. A web page is enough for people, and here is [a template for it](how-to-write-a-security-advisory-template.html). A CSAF file helps customers who follow dozens of suppliers.

## Where to start

1. An SBOM from every build. It costs one step in the pipeline, and everything else depends on it.
2. A page with security advisories and a contact address for reports.
3. VEX for the vulnerabilities customers ask about most often, not for the whole list at once.
4. CSAF, when the first customer asks for a file, or when you have more than a few advisories a year.

None of these files says whether the customer has installed the fix. That needs data from the running installation.

Aftory imports SBOMs in both formats, imports and exports OpenVEX and CycloneDX VEX, and prepares advisories in CSAF 2.0 from assessments that a person approved. You sign and publish them yourself.
