# syntax=docker/dockerfile:1
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Behind a TLS-inspecting proxy, pass its CA as the build secret "build_ca"; it never enters the image.
FROM node:22-alpine AS build
WORKDIR /src/src/Web
COPY src/Web/package.json src/Web/package-lock.json ./
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/build_ca; fi && \
    npm ci --no-fund --no-audit
COPY src/Web ./
# brand assets shared with the site (canonical Afi geometry)
COPY assets /src/assets
RUN npm run build

FROM nginx:1.30-alpine AS runtime
# Package fixes newer than the base image (PSCP-104, docs/92 §5); scripts/image-scan.sh checks the result.
RUN --mount=type=secret,id=build_ca,required=false \
    if [ -s /run/secrets/build_ca ]; then export SSL_CERT_FILE=/run/secrets/build_ca; fi && \
    apk upgrade --no-cache
COPY deploy/nginx/nginx.conf /etc/nginx/nginx.conf
COPY deploy/nginx/locations.conf /etc/nginx/aftory/locations.conf
# Plain HTTP by default (development, or behind the operator's TLS proxy); the distribution mounts deploy/nginx/https.conf here.
COPY deploy/nginx/http.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/src/Web/dist /usr/share/nginx/html
COPY LICENSE.md NOTICE.md /usr/share/nginx/legal/
USER 101
EXPOSE 8080 8443
