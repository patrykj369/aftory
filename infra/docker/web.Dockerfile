# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
FROM node:22-alpine AS build
WORKDIR /src/src/Web
COPY src/Web/package.json src/Web/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY src/Web ./
# brand assets shared with the site (canonical Afi geometry)
COPY assets /src/assets
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
COPY infra/docker/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/src/Web/dist /usr/share/nginx/html
COPY LICENSE.md NOTICE.md /usr/share/nginx/legal/
EXPOSE 8080
