#!/bin/bash
# Proxy run: the published image's /app (unmodified, extracted) on the arm64 twin of its own base image.
# usage: run-profile.sh <envfile> [network] [name] [extra podman args...]
S=/tmp/claude-1000/-home-agent-code/8392e216-e73d-4952-9aec-d9c9990db9e6/scratchpad
ENVF=$1; NET=${2:-pubdata-net}; NAME=${3:-pubdata-profile}; shift 3 2>/dev/null || shift $#
podman rm -f "$NAME" >/dev/null 2>&1
podman run -d --name "$NAME" --network "$NET" --network-alias profile \
  -v $S/profile/app:/app:ro -w /app --user 1000:3000 \
  -v /home/agent/code/.worktrees/published-data/localtest/certs:/certs:ro \
  -v $S/tls/bundle.pem:/etc/pubdata/bundle.pem:ro \
  --env-file "$ENVF" "$@" \
  mcr.microsoft.com/dotnet/aspnet:11.0.1-alpine3.24@sha256:2ed709f1f77e0d3fd033bbf28d8b183ad636e0fe7aae11eb6a58c78b5d5ea11c \
  dotnet Altinn.Profile.dll
