<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Installing the customer portal

[Polska wersja](INSTALL.pl.md). The portal shows a customer its own data: which releases run at its sites, what was fixed, and the files you chose to share. It is a small separate container for a server that your customers can reach.

**Aftory itself stays inside your network.** It sends encrypted copies to the portal. The portal cannot read them, does not know the names of your customers, and never calls Aftory. The key is in the link you give to the customer, in the part after `#`, which a browser does not send to any server.

## 1. What you need

- A server with Docker that can be reached from the internet, a domain name, and your own proxy with a TLS certificate.
- `https` traffic from the Aftory worker to this one address.

## 2. Install

1. `sha256sum -c aftory-portal-<version>.tar.gz.sha256`, then unpack the bundle on the portal's server.
2. `docker load -i images/aftory-portal-image-<version>.tar`
3. Copy `.env.example` to `.env`, set its mode to 600, and enter `AFTORY_CUSTOMER_PORTAL_TOKEN`, for example from `openssl rand -hex 32`.
4. `docker compose up -d`. The portal listens on `127.0.0.1:8088`.
5. In your proxy, send the domain to this address, with TLS and the header `X-Forwarded-For`. Allow requests of at least 64 MiB.
6. In the `.env` of Aftory, set `AFTORY_CUSTOMER_PORTAL_URL` to the public address and `AFTORY_CUSTOMER_PORTAL_TOKEN` to the same token, then run `./aftoryctl up`.

An administrator or Security Manager then creates a link on the customer's page in Aftory. Whoever has a working link can read the data, so pass it on with care. Links always expire and can be revoked.

## 3. Running it

- **Upgrade:** load the image of the new bundle, set `AFTORY_VERSION` in `.env`, run `docker compose up -d`. Upgrade the portal before Aftory.
- **Backup:** not needed. Aftory sends every working link again within an hour.
- **New token:** change it here and in Aftory. Links keep working.
- **New address:** revoke the links first. A link leads to the address it was created with.
- **Publishing path:** only Aftory uses `/publish/`. In your proxy you can limit it to the address your company calls from.
- **Health:** `GET /health/live`.
