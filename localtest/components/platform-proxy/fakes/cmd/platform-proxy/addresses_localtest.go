//go:build localtest

// localtest: patch 0003 moved upstream's two listen addresses into a file built without the localtest tag. A localtest
// build reads them from the environment, with upstream's ports as the defaults, so that the supervisor
// (cmd/localtest-supervisor) can run one proxy per service owner in one container, each on loopback ports of its own.
package main

const (
	localListenAddressEnv = "PLATFORM_PROXY_LOCAL_LISTEN_ADDRESS"
	localHealthAddressEnv = "PLATFORM_PROXY_LOCAL_HEALTH_ADDRESS"
)

var (
	// listenAddress serves apps' requests.
	listenAddress = envOr(localListenAddressEnv, ":5040")
	// healthAddress serves the probes, and forwards nothing.
	healthAddress = envOr(localHealthAddressEnv, ":5041")
)
