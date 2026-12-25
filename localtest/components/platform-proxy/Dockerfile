# The platform proxy (Altinn/altinn-studio src/Runtime/platform-proxy), built from the vendored tree with the localtest
# patches and fakes, with the localtest build tag.
# Build context: the component folder (localtest/components/platform-proxy).
#
# Mirrors vendor/src/Runtime/platform-proxy/Dockerfile (upstream's) stage for stage. Every difference is marked
# "localtest:". When re-pinning, diff that file against the previous pin and carry the change over here (see
# vendor/UPSTREAM.md).

# localtest: upstream's image with its registry, which Podman needs for a short name outside a terminal.
FROM --platform=$BUILDPLATFORM docker.io/library/golang:1.27.3-trixie@sha256:fbb7ae40b62ff8afe31662df570d39b4f5052ac32b90dae8e60d7657a20a74f4 AS builder
ARG TARGETOS
ARG TARGETARCH

# The build context is src/: the proxy builds against the shared Go module in common/go, which its
# go.mod replaces with that directory. Dockerfile.dockerignore keeps the context to the two modules.
# localtest: the context is the component folder; the two modules are under vendor/src/, in the same layout.
WORKDIR /src/Runtime/platform-proxy

COPY vendor/src/common/go/go.mod vendor/src/common/go/go.sum /src/common/go/
COPY vendor/src/Runtime/platform-proxy/go.mod vendor/src/Runtime/platform-proxy/go.sum ./

# localtest: Go downloads through the sandbox's TLS-intercepting proxy only with SSL_CERT_FILE; the bundle is mounted
# there in the sandbox and absent in CI.
RUN if [ -r /run/agent/tls/ca-bundle.pem ]; then export SSL_CERT_FILE=/run/agent/tls/ca-bundle.pem; fi; \
    go mod download

COPY vendor/src/common/go/ /src/common/go/
COPY vendor/src/Runtime/platform-proxy/ ./

# localtest: the patches (each moves a piece of upstream's code into a file built without the localtest tag; git apply
# --check first, so a patch that no longer applies fails the build), then the fakes, the files built with the tag.
COPY patches/ /patches/
RUN cd /src && git apply --check -p2 /patches/*.patch && git apply -p2 /patches/*.patch
COPY fakes/ ./

# The commit the image is built from, reported as service.version. "dev" in local builds.
ARG SERVICE_VERSION=dev
# localtest: -tags localtest.
RUN CGO_ENABLED=0 GOOS=${TARGETOS} GOARCH=${TARGETARCH} go build -tags localtest \
    -ldflags "-X altinn.studio/platform-proxy/internal/telemetry.serviceVersion=${SERVICE_VERSION}" \
    -o /app/platform-proxy ./cmd/platform-proxy
# localtest: the supervisor (fakes/cmd/localtest-supervisor), the entrypoint: one unmodified proxy per service owner the
# front door has registered apps for, each on loopback ports of its own (patch 0003).
RUN CGO_ENABLED=0 GOOS=${TARGETOS} GOARCH=${TARGETARCH} go build -tags localtest \
    -o /app/localtest-supervisor ./cmd/localtest-supervisor

FROM scratch

WORKDIR /app

COPY --from=builder /app/platform-proxy /app/localtest-supervisor ./

# localtest: the apps' port, the supervisor's, which sends each request to its org's proxy; the probes are on 5041 (the
# manifest's healthPort), the supervisor's, live while every proxy it runs is.
EXPOSE 5040

COPY --from=builder /etc/passwd /etc/passwd
# The proxy verifies the platform's certificate against these, scratch has none
COPY --from=builder /etc/ssl/certs/ca-certificates.crt /etc/ssl/certs/ca-certificates.crt
USER nobody

# localtest: the supervisor, which starts ./platform-proxy per service owner.
ENTRYPOINT ["./localtest-supervisor"]
