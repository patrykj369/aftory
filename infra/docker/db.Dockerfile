# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# PostgreSQL as the self-hosted distribution ships it (PSCP-104, docs/49 §1): the official image with the current package
# fixes, started as the postgres user. Without a root start gosu is not needed, so it goes. Development keeps the plain image.
# Behind a TLS-inspecting proxy, pass its CA as the build secret "build_ca"; it never enters the image.
FROM postgres:17-alpine AS runtime
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then export SSL_CERT_FILE=/run/secrets/build_ca; fi && \
    apk upgrade --no-cache && rm -f /usr/local/bin/gosu
USER postgres
