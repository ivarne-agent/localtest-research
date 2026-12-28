# Vendored Altinn Authentication built with the localtest overrides.
# Build context: the component folder (localtest/components/authentication).
#
# Mirrors the image altinn-auth releases: src/apps/Altinn.Authentication/docker-bake.hcl builds
# src/apps/Altinn.Authentication/containers/Dockerfile.api with the named contexts aspnet-builder and aspnet-runtime,
# which are the repository's shared containers/Dockerfile.aspnet-builder and -runtime (vendored as vendor/containers/).
# Podman has no bake, so the three files follow each other here and the context names become stage names; otherwise
# their lines are upstream's, in order. (The app folder's own Dockerfile is no longer what production deploys.) Every
# difference is marked "localtest:". When re-pinning, diff the three files against the previous pin and carry the
# change over here (see vendor/UPSTREAM.md).

# --- containers/Dockerfile.aspnet-builder (bake target aspnet-builder)
# Chiseled has no SDK image; use the matching Ubuntu release for builds.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:e180aaae898a345ae78ff75c972c67f5ab4ea94c20587f57f0ac11aa8a04b08a AS aspnet-builder
WORKDIR /src
# localtest: upstream copies the repository's src/ to /src. Here the sources keep the component layout under /src
# (vendor/ next to the overrides, which decide "vendored" by that path), and only vendor/src goes in. The two
# variables redirect MSBuild's Directory.Build.props/targets lookup to the overrides: they import the vendored ones,
# define LOCALTEST and compile fakes/ into the host. No vendored csproj is edited.
COPY localtest.build.props localtest.build.targets ./
COPY fakes/ fakes/
COPY vendor/src vendor/src
ENV DirectoryBuildPropsPath=/src/localtest.build.props \
    DirectoryBuildTargetsPath=/src/localtest.build.targets

# --- containers/Dockerfile.aspnet-runtime (bake target aspnet-runtime)
# Prepare files outside the runtime: chiseled has no shell or package manager.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:e180aaae898a345ae78ff75c972c67f5ab4ea94c20587f57f0ac11aa8a04b08a AS setup
RUN mkdir -p /rootfs/usr/lib /rootfs/etc /rootfs/tmp/logtelemetry \
    && cp -L /usr/lib/*/libgssapi_krb5.so.2 /usr/lib/*/libkrb5.so.3 \
        /usr/lib/*/libk5crypto.so.3 /usr/lib/*/libcom_err.so.2 \
        /usr/lib/*/libkrb5support.so.0 /usr/lib/*/libkeyutils.so.1 \
        /usr/lib/*/libresolv.so.2 /rootfs/usr/lib/ \
    && printf 'root:x:0:0:root:/root:/bin/false\ndotnet:x:1000:3000::/app:/bin/false\n' > /rootfs/etc/passwd \
    && printf 'root:x:0:\ndotnet:x:3000:\n' > /rootfs/etc/group \
    && chown 1000:3000 /rootfs/tmp/logtelemetry
# localtest: /home/dotnet, the app user's writable home (see the final stage). And /tmp keeps the base image's mode
# (1777): copying /rootfs/ over it with buildah (podman build) applies the staged directory's 755, so the app user could
# not write temporary files (as Access Management found). Whether BuildKit, which upstream releases with, behaves the
# same, or production mounts its own /tmp, is not verified.
RUN chmod 1777 /rootfs/tmp \
    && mkdir -p /rootfs/home/dotnet && chown 1000:3000 /rootfs/home/dotnet

# The extra variant includes timezone data and ICU. Keep Kerberos support from
# the matching Ubuntu SDK and preserve the existing dotnet UID/GID.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8 AS aspnet-runtime
COPY --from=setup /rootfs/ /
WORKDIR /app
USER dotnet

EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
# The Kerberos libraries above make Npgsql's default GssEncryptionMode=Prefer run native
# Kerberos code on every new physical connection. Our databases use Entra tokens, so never
# attempt GSS encryption. Npgsql reads PGGSSENCMODE; a connection string setting still wins.
ENV PGGSSENCMODE=disable

# --- src/apps/Altinn.Authentication/containers/Dockerfile.api
FROM aspnet-builder AS build
# localtest: the host project sits under vendor/ (see the builder stage).
RUN dotnet publish /src/vendor/src/apps/Altinn.Authentication/src/Altinn.Platform.Authentication -f net10.0 -c Release -o /app

FROM aspnet-runtime AS final
COPY --from=build /app .
# localtest: settings production gets from its deployment. The stack reaches the service on 5101 (the localtest
# app's upstream table). Development keeps the data-protection keys under the user's home (production keeps them in
# Azure Blob), and the runtime's HOME=/app is not writable by the app user, so ASP.NET finds no key folder and the host
# fails at start; HOME is the writable /home/dotnet made in the setup stage, as the Alpine image's adduser made it. No
# HEALTHCHECK: podman builds OCI images, which drop the instruction; studioctl polls the health endpoint instead.
ENV ASPNETCORE_ENVIRONMENT=Development \
    ASPNETCORE_URLS=http://+:5101 \
    HOME=/home/dotnet
ENTRYPOINT ["dotnet", "Altinn.Platform.Authentication.dll"]
