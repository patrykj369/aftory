<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 106. Poczta organizacji (PSCP-158)

[← Konta w Aftory](105_LOCAL_ACCOUNTS.md) · [Podłączenie produktu →](107_CONNECT_PRODUCT.md) · [Alerty bezpieczeństwa](69_SECURITY_ALERTS.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje, ADR-041](09_DECISIONS_RISKS.md)

Decyzja właściciela z 2026-12-26: Aftory ma mieć skrzynkę SMTP, a gdy jest ustawiona, zaproszenie idzie też e-mailem. Link dalej widać na ekranie, więc bez poczty wszystko działa jak dotąd.

## 1. Skąd wychodzi poczta

| Skrzynka | Kto ją ustawia | Kiedy jest używana |
|---|---|---|
| Organizacji | Administrator w **Ustawienia → Poczta** | Zawsze, gdy jest ustawiona |
| Całej instalacji | Operator w `.env`, `AFTORY_ALERT_SMTP_*` | Gdy organizacja nie ma własnej |
| Żadna | | Aftory pokazuje linki, a alerty i komunikaty mówią, że e-mail nie działa |

Z tej samej skrzynki idą zaproszenia, linki do nowego hasła, alerty bezpieczeństwa, kody potwierdzające adres i komunikaty do klientów. `AFTORY_COMMS_FROM` i `AFTORY_COMMS_REPLY_TO` dotyczą tylko skrzynki instalacji; skrzynka organizacji ma własnego nadawcę i własny adres do odpowiedzi.

## 2. Ustawianie

Administrator podaje serwer, port, użytkownika, hasło, nadawcę i adres dla wiadomości próbnej. **Ustawienia zapisują się tylko wtedy, gdy serwer przyjmie tę wiadomość.** W przeciwnym razie ekran mówi, co jest nie tak: nazwa lub port, certyfikat, logowanie, adres odbiorcy albo nadawca. Przyjęcie przez serwer nie dowodzi, że wiadomość dotarła, dlatego ekran prosi, żeby to sprawdzić.

- Porty 587, 25 i 2525. Port 465 (TLS od pierwszego bajtu) nie działa; ten sam serwer zwykle przyjmuje pocztę na 587.
- Hasło idzie tylko połączeniem szyfrowanym (STARTTLS) ze sprawdzonym certyfikatem. Własny urząd certyfikacji dodaje się jak dla innych połączeń (`tls/ca`, INSTALL §3).
- Zapisane hasło nigdy nie wraca na ekran. Po zmianie serwera, portu albo użytkownika trzeba je wpisać ponownie, więc nie da się go wysłać na podstawiony serwer.
- Linki w wiadomościach wymagają adresu instalacji, `AFTORY_PUBLIC_URL`. Bez niego linki są tylko na ekranie, a ekran podaje przyczynę.

**Microsoft 365.** Microsoft wyłącza logowanie hasłem przez SMTP: od końca stycznia 2027 domyślnie, a najmniejsze firmy mogą to odłożyć do 31 marca 2027 ([zapowiedź Exchange](https://techcommunity.microsoft.com/blog/exchange/reminder-smtp-auth-basic-authentication-will-be-disabled-by-default-soon/4583078)). Aftory nie umie jeszcze logować się przez OAuth. Taka firma potrzebuje przekaźnika bez logowania w swojej sieci albo skrzynki u innego dostawcy.

## 3. Dla operatora

| Zmienna | Znaczenie |
|---|---|
| `AFTORY_ALERT_SMTP_HOST`, `_PORT`, `_STARTTLS`, `_USER`, `_PASSWORD`, `_FROM` | Skrzynka całej instalacji |
| `AFTORY_MAIL_ALLOWED_HOSTS` | Serwery, które administrator może wpisać, po przecinku, także `*.example.com`. Puste: dowolny na portach pocztowych. `serwer:port` dopuszcza też inny port |
| `AFTORY_PUBLIC_URL` | Początek każdego linku |
| `AFTORY_ALERT_LANGUAGE` | Język, gdy ekran go nie poda. Zaproszenie i link do hasła są w języku administratora, który je wysyła |

Serwer pocztowy muszą osiągać kontenery `api` i `worker`. Gdy organizacje są obce operatorowi, warto ustawić `AFTORY_MAIL_ALLOWED_HOSTS`, bo inaczej administrator może sprawdzić, które adresy w sieci serwera odpowiadają na portach pocztowych.

## 4. Zaproszenie i link do hasła

Wysyłka jest częścią tej samej czynności, dlatego administrator od razu widzi wynik: wysłano na adres, nie wysłano i dlaczego, albo poczta nie jest ustawiona. Nieudana wysyłka nie unieważnia linku. Aftory nie ponawia jej w tle: administrator przekazuje link sam albo tworzy nowy przyciskiem **Nowy link**.

Token istnieje tylko w odpowiedzi i w wiadomości. W bazie jest jego SHA-256, w audycie tylko to, że wiadomość wyszła albo nie. Wiadomość to zwykły tekst z imieniem i nazwiskiem, organizacją, loginem i jednym linkiem.

Kto czyta skrzynkę zaproszonej osoby, ten może użyć linku. Dlatego link działa raz, wygasa i ginie po wydaniu nowego albo wycofaniu zaproszenia.

## 5. Sprawdzenie

Testy: `InvitedPeopleTests`, `MailRulesTests`, `MailSettings.test.tsx`, `Members.test.tsx`, `AcceptInvitation.test.tsx`. Osobno, 2026-12-26, w przeglądarce z serwerem Mailpit wymagającym STARTTLS i logowania: złe hasło, certyfikat na inną nazwę, nieistniejący serwer, zamknięty port, zapis, zaproszenie z listu, ustawienie hasła, logowanie loginem i e-mailem, link do nowego hasła. **Nie sprawdzono u publicznego dostawcy poczty.**
