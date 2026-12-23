<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Instalacja portalu klienta

[English version](INSTALL.md). Portal pokazuje klientowi jego własne dane: jakie wydania u niego działają, co naprawiono i pliki, które chcesz udostępnić. To mały osobny kontener na serwer dostępny dla klientów.

**Samo Aftory zostaje w Twojej sieci.** Wysyła na portal zaszyfrowane kopie. Portal nie potrafi ich odczytać, nie zna nazw klientów i nigdy nie łączy się z Aftory. Klucz jest w linku, który dajesz klientowi, w części po `#`, której przeglądarka nie wysyła na żaden serwer.

## 1. Co jest potrzebne

- Serwer z Dockerem dostępny z internetu, domena i własne proxy z certyfikatem TLS.
- Ruch `https` od workera Aftory do tego jednego adresu.

## 2. Instalacja

1. `sha256sum -c aftory-portal-<wersja>.tar.gz.sha256`, potem rozpakuj paczkę na serwerze portalu.
2. `docker load -i images/aftory-portal-image-<wersja>.tar`
3. Skopiuj `.env.example` do `.env`, ustaw tryb 600 i wpisz `AFTORY_CUSTOMER_PORTAL_TOKEN`, na przykład z `openssl rand -hex 32`.
4. `docker compose up -d`. Portal słucha na `127.0.0.1:8088`.
5. W swoim proxy skieruj domenę na ten adres, z TLS i nagłówkiem `X-Forwarded-For`. Dopuść żądania do co najmniej 64 MiB.
6. W `.env` Aftory ustaw `AFTORY_CUSTOMER_PORTAL_URL` na publiczny adres i `AFTORY_CUSTOMER_PORTAL_TOKEN` na ten sam token, potem uruchom `./aftoryctl up`.

Administrator albo Security Manager tworzy potem link na stronie klienta w Aftory. Kto ma działający link, ten czyta dane, więc przekazuj go ostrożnie. Każdy link wygasa i można go odwołać.

## 3. Prowadzenie

- **Aktualizacja:** załaduj obraz z nowej paczki, ustaw `AFTORY_VERSION` w `.env` i uruchom `docker compose up -d`. Portal aktualizuj przed Aftory.
- **Kopia:** niepotrzebna. Aftory wyśle każdy działający link ponownie w ciągu godziny.
- **Nowy token:** zmień go tutaj i w Aftory. Linki działają dalej.
- **Nowy adres:** najpierw odwołaj linki. Link prowadzi pod adres, z którym powstał.
- **Ścieżka wysyłania:** z `/publish/` korzysta tylko Aftory. W proxy możesz ją ograniczyć do adresu, z którego wychodzi ruch firmy.
- **Zdrowie:** `GET /health/live`.
