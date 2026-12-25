//go:build localtest

// localtest: patch 0002 asks plainHTTPUpstreamAllowed before parseUpstream refuses an http origin. The stack's platform
// is the front door on plain http (the public origin, http://local.altinn.cloud:8000 by default), so the manifest sets
// PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM=true. Without it a localtest build keeps upstream's https rule.
package main

import "os"

const allowHTTPUpstreamEnv = "PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM"

func plainHTTPUpstreamAllowed() bool {
	return os.Getenv(allowHTTPUpstreamEnv) == "true"
}
