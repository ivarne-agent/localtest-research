//go:build localtest

// Command localtest-supervisor is the localtest platform proxy's entrypoint: one unmodified upstream proxy process per
// service owner. A runtime cluster belongs to one service owner, so upstream reads PLATFORM_PROXY_SERVICEOWNER once and
// signs and identifies for that owner only; production runs one proxy per owner's cluster. The local stack hosts apps of
// any org, so this supervisor runs a ./platform-proxy process for each org the front door has registered apps for (GET
// PLATFORM_PROXY_LOCAL_APPS_URL, every second), each with its own PLATFORM_PROXY_SERVICEOWNER and loopback ports
// (patch 0003), stops it when the org's last app goes, restarts one that exits, and sends each request on :5040 to the
// proxy of the org in its l5d-client-id: the front door sets that header to the app's service account,
// <org>-<app>-deployment, and an org code has no hyphen. The proxy identifies the app itself, so a request that reaches
// the wrong proxy is refused there. :5041/health/live answers 200 while every proxy it runs is alive.
package main

import (
	"context"
	"errors"
	"log/slog"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"

	"altinn.studio/platform-proxy/internal/log"
)

const (
	appsURLEnv        = "PLATFORM_PROXY_LOCAL_APPS_URL"
	proxyBinaryEnv    = "PLATFORM_PROXY_LOCAL_PROXY_BINARY"
	defaultBinary     = "./platform-proxy"
	listenAddress     = ":5040"
	healthAddress     = ":5041"
	firstProxyPort    = 15040
	stopTimeout       = 10 * time.Second
	readHeaderTimeout = 10 * time.Second
)

func main() {
	logger := log.NewComponent("supervisor")
	if err := run(logger); err != nil {
		logger.Error("The platform proxy supervisor failed", "error", err)
		os.Exit(1)
	}
}

func run(logger *slog.Logger) error {
	appsURL := os.Getenv(appsURLEnv)
	if appsURL == "" {
		return errors.New(appsURLEnv + " must name the front door's app list, such as http://localtest:8080/localtest/api/apps")
	}
	binary := os.Getenv(proxyBinaryEnv)
	if binary == "" {
		binary = defaultBinary
	}
	s := newSupervisor(logger, appsURL, execStarter(binary), loopbackPorts(firstProxyPort))

	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGTERM, os.Interrupt)
	defer stop()
	s.sync(ctx)
	go s.run(ctx)

	server := &http.Server{Addr: listenAddress, Handler: s, ReadHeaderTimeout: readHeaderTimeout}
	health := &http.Server{Addr: healthAddress, Handler: s.healthHandler(), ReadHeaderTimeout: readHeaderTimeout}
	serveErr := make(chan error, 2)
	go func() { serveErr <- server.ListenAndServe() }()
	go func() { serveErr <- health.ListenAndServe() }()
	logger.Info("Running a platform proxy per service owner with registered apps", "apps", appsURL)

	var err error
	select {
	case <-ctx.Done():
	case err = <-serveErr:
	}
	shutdown, cancel := context.WithTimeout(context.Background(), stopTimeout)
	defer cancel()
	_ = server.Shutdown(shutdown)
	_ = health.Shutdown(shutdown)
	s.stopAll()
	if errors.Is(err, http.ErrServerClosed) {
		return nil
	}
	return err
}
