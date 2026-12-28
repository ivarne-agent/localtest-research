# The browser-test runner as an image, so an app developer needs no Node: Node, Chromium's headless shell of the
# Playwright version in ts/package.json (the one browser the runner drives in a container), and the runner compiled to
# JavaScript with its production dependencies and the spec. No TypeScript sources, dev dependencies, Firefox or WebKit.
#   podman build -t localtest-browser-tests localtest/browser-tests
# How studioctl runs it: README.md, "Without Node: studioctl app test". Published by .github/workflows/images.yml as
# localtest-browser-tests; the manifest's tools.browserTests pins it.
# The multi-arch index (amd64, arm64) of docker.io/library/node:24-bookworm-slim (Node 24.24.0).
ARG NODE_IMAGE=docker.io/library/node:24-bookworm-slim@sha256:57701ab7c5e907b8a28c043c4ae5dad66156fc2016bc05602f07d688cf2c0202

FROM ${NODE_IMAGE} AS build
WORKDIR /opt/browser-tests/ts
COPY ts/package.json ts/package-lock.json ./
# Behind a TLS-intercepting proxy the build host's CA must be trusted for the install; the variable is set for this
# command only (Buildah drops default variables in build stages), never persisted. Elsewhere (CI) the file is absent.
RUN if [ -r /run/agent/tls/ca-bundle.pem ]; then export NODE_EXTRA_CA_CERTS=/run/agent/tls/ca-bundle.pem; fi; \
    npm ci --no-audit --no-fund
COPY ts/tsconfig.json ts/tsconfig.build.json ./
COPY ts/src ./src
# The JavaScript Node runs (relative imports rewritten from .ts to .js), then the dev dependencies (TypeScript, types)
# out of node_modules, and the source maps no one reads in the image.
RUN npx tsc -p tsconfig.build.json \
    && npm prune --omit=dev --no-audit --no-fund \
    && find node_modules -name '*.map' -delete

FROM ${NODE_IMAGE}
# Where Playwright puts the browser and playwright-core looks for it, readable by any user (studioctl runs the
# container as the developer's uid).
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
WORKDIR /opt/browser-tests/ts
COPY --from=build /opt/browser-tests/ts/package.json ./
COPY --from=build /opt/browser-tests/ts/node_modules ./node_modules
# Chromium's headless shell (what playwright-core launches headless; --headed is for the runner on the host) and the
# Debian packages it needs (Playwright's own list), downloaded by playwright-core's installer. The CA as above.
# Playwright's list also has what a headed browser needs (the X virtual framebuffer, with Mesa and LLVM, about 180 MB)
# and fonts for Chinese, Japanese and Thai and a bitmap fallback; the headless shell renders with its own SwiftShader,
# and the Latin fonts and emoji stay, so those are removed again in the same layer.
RUN if [ -r /run/agent/tls/ca-bundle.pem ]; then export NODE_EXTRA_CA_CERTS=/run/agent/tls/ca-bundle.pem; fi; \
    node node_modules/playwright-core/cli.js install --with-deps --only-shell chromium \
    && apt-get purge -y --auto-remove xvfb xfonts-encodings xfonts-utils xfonts-scalable \
       fonts-wqy-zenhei fonts-ipafont-gothic fonts-tlwg-loma-otf fonts-unifont \
    && rm -rf /var/lib/apt/lists/* /var/cache/apt/archives /var/log/apt /var/log/dpkg.log /tmp/* /root/.npm \
    && chmod -R a+rX "$PLAYWRIGHT_BROWSERS_PATH"
COPY spec /opt/browser-tests/spec
COPY --from=build /opt/browser-tests/ts/dist ./dist

USER node
WORKDIR /work
ENTRYPOINT ["node", "/opt/browser-tests/ts/dist/cli.js"]
CMD ["--help"]
