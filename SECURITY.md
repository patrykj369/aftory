<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Security policy

[Polski niżej](#polityka-bezpieczeństwa)

## Report a vulnerability

Write to **contact@patrykjablonski.cloud** with "Security" in the subject. Please do not open a public issue for a vulnerability.

Helpful to include: the Aftory version or commit, the part it concerns (application, collector SDK, customer portal, installation), steps to reproduce, and what an attacker gains. Use invented data. Please do not send secrets, personal data or data of a real company. If the details are sensitive, say so in the first message and we will agree on an encrypted channel.

You can write in English or Polish. You may stay anonymous.

## What happens next

One person maintains Aftory, so these are goals, not guarantees:

| Step | Goal |
|---|---|
| A person confirms that the report arrived | 5 working days |
| First assessment: confirmed, not confirmed, or a question | 14 days |
| Fix or a way to limit the risk for a confirmed vulnerability | as soon as possible, by severity; you get the planned date with the assessment |

We agree on the publication date together. The usual limit is 90 days from the report, sooner when the fix is out, later only if both sides agree. The advisory names you if you wish. There is no reward programme.

If somebody already uses the vulnerability against real installations, write that in the subject. Such a report goes first, and the law may require us to notify the authorities within 24 hours.

## Scope

In scope: the code in this repository and official release bundles.

Please test only installations that belong to you or whose owner agreed to it. Aftory runs on its users' own servers, and this policy cannot give permission to test them. Tests that disrupt other people's systems and social engineering are out of scope.

Vulnerabilities in third-party components should go to their authors. Tell us too if Aftory makes them exploitable.

## Supported versions

There is no public release yet. The code in `main` is work in progress and is not meant for production use. From the first release, the newest version will get free security fixes for at least one year. The month in which support ends will be stated here on the release day.

Fixed vulnerabilities will be published as [security advisories](https://github.com/patrykj369/aftory/security/advisories) of this repository and in the release notes.

---

# Polityka bezpieczeństwa

## Jak zgłosić podatność

Napisz na **contact@patrykjablonski.cloud** z tematem zaczynającym się od „Security”. Prosimy nie opisywać podatności w publicznym zgłoszeniu na GitHubie.

Przyda się: wersja Aftory albo commit, część, której to dotyczy (aplikacja, SDK kolektora, portal klienta, instalacja), kroki do odtworzenia i to, co zyskuje atakujący. Użyj danych zmyślonych. Prosimy nie przysyłać sekretów, danych osobowych ani danych prawdziwej firmy. Jeżeli szczegóły są wrażliwe, napisz to w pierwszej wiadomości, a ustalimy szyfrowany kanał.

Można pisać po polsku i po angielsku. Można pozostać anonimowym.

## Co dalej

Aftory rozwija jedna osoba, więc to są cele, a nie gwarancje:

| Krok | Cel |
|---|---|
| Człowiek potwierdza, że zgłoszenie dotarło | 5 dni roboczych |
| Pierwsza ocena: potwierdzona, niepotwierdzona albo pytanie | 14 dni |
| Poprawka albo sposób ograniczenia ryzyka dla potwierdzonej podatności | jak najszybciej, zależnie od wagi; planowaną datę podamy razem z oceną |

Datę publikacji ustalamy wspólnie. Zwykła granica to 90 dni od zgłoszenia, wcześniej, gdy poprawka jest gotowa, później tylko za zgodą obu stron. W komunikacie wymienimy osobę zgłaszającą, jeżeli tego chce. Programu nagród nie ma.

Jeżeli ktoś już wykorzystuje podatność przeciwko prawdziwym instalacjom, napisz to w temacie. Takie zgłoszenie idzie pierwsze, a prawo może wymagać od nas powiadomienia organów w ciągu 24 godzin.

## Zakres

Dotyczy kodu z tego repozytorium i oficjalnych paczek wydań.

Prosimy badać tylko instalacje własne albo takie, na które zgodził się ich właściciel. Aftory działa na serwerach użytkowników i ta polityka nie może dać zgody na ich badanie. Poza zakresem są testy zakłócające cudze systemy i socjotechnika.

Podatności w składnikach innych autorów należy zgłaszać ich autorom. Napisz też do nas, jeżeli przez Aftory da się je wykorzystać.

## Wspierane wersje

Nie ma jeszcze publicznego wydania. Kod w `main` jest w budowie i nie jest przeznaczony do użytku produkcyjnego. Od pierwszego wydania najnowsza wersja będzie dostawać bezpłatne poprawki bezpieczeństwa przez co najmniej rok. Miesiąc, w którym wsparcie się kończy, podamy tutaj w dniu wydania.

Naprawione podatności będą publikowane jako [komunikaty bezpieczeństwa](https://github.com/patrykj369/aftory/security/advisories) tego repozytorium i w notatkach wydania.
