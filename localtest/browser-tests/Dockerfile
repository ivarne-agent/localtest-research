# The browser-test runner as an image, so an app developer needs no Node: Playwright's image (Node and the browsers
# of the same Playwright version as playwright-core in ts/package.json), plus the runner and the spec.
#   podman build -t localtest-browser-tests localtest/browser-tests
# How to run it against a stack on the host or on the stack's network: README.md, "Without Node: the container".
# The multi-arch index (amd64, arm64) of mcr.microsoft.com/playwright:v1.66.0-noble.
FROM mcr.microsoft.com/playwright:v1.66.0-noble@sha256:34fd38488e4367bb217f88795119f8f07eb2822ee8684d7f24d3430945319bbe

WORKDIR /opt/browser-tests/ts
COPY ts/package.json ts/package-lock.json ./
# Behind a TLS-intercepting proxy the build host's CA must be trusted for the install; the variable is set for this
# command only (Buildah drops default variables in build stages), never persisted.
RUN if [ -f /run/agent/tls/ca-bundle.pem ]; then export NODE_EXTRA_CA_CERTS=/run/agent/tls/ca-bundle.pem; fi; \
    npm ci --omit=dev --no-audit --no-fund && npm cache clean --force
COPY spec /opt/browser-tests/spec
COPY ts/src ./src

ENV BROWSER_TESTS_SPEC_DIR=/opt/browser-tests/spec
USER pwuser
WORKDIR /work
ENTRYPOINT ["node", "/opt/browser-tests/ts/src/cli.ts"]
CMD ["--help"]
