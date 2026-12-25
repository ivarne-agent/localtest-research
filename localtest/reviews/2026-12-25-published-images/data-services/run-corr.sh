#!/bin/bash
# Proxy run: the published Correspondence image's /app (unmodified, extracted) on the arm64 twin of its base (aspnet:10.0.16-noble).
S=/tmp/claude-1000/-home-agent-code/8392e216-e73d-4952-9aec-d9c9990db9e6/scratchpad
ENVF=$1; shift
podman rm -f pubdata-correspondence >/dev/null 2>&1
podman run -d --name pubdata-correspondence --network localtest-v2_network --network-alias correspondence \
  --add-host local.altinn.cloud:10.89.2.1 --add-host af.local.altinn.cloud:10.89.2.1 \
  -v $S/corr/app:/app:ro -w /app --user 999:999 --tmpfs /mnt/storage:mode=1777 \
  -v $S/tls/bundle.pem:/etc/pubdata/bundle.pem:ro \
  -e ASPNETCORE_URLS=http://+:2525 \
  --env-file "$ENVF" "$@" \
  mcr.microsoft.com/dotnet/aspnet:10.0.16-noble dotnet Altinn.Correspondence.API.dll
