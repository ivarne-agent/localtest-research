package apptest

import (
	"errors"
	"fmt"
	"os"
	"path"
	"path/filepath"
	"strconv"
	"strings"

	"altinn.studio/devenv/pkg/container/types"
)

const (
	// DevImage is the runner image a --dev-runner build produces, named as env up names a --dev-<container> build.
	DevImage = "localtest-v2-dev-browser-tests"

	// containerPrefix names the runner container: localtest-v2-browser-tests-<org>-<app>, one per app.
	containerPrefix = "localtest-v2-browser-tests-"
	// aliasPrefix is the runner's alias on the stack's network, browser-tests-<org>-<app>, where an app container
	// reaches its fakes.
	aliasPrefix = "browser-tests-"

	// appMount is where the app's checkout is in the runner container, read-only: the runner's working directory (the
	// image's WORKDIR), so it prints a test's path as it is below the app on the host.
	appMount = "/work"
	// testsMount is the parent of the read-only mounts of test folders outside the app.
	testsMount = "/tests"
	// ResultsMount is where the results folder is in the runner container, the one folder it writes to.
	ResultsMount = "/results"

	// SchemaFile is the per-app schema's name beside the tests; the runner writes it to the results folder
	// (schemaOut) and studioctl copies it there.
	SchemaFile = "app-tests.schema.json"
	schemaOut  = ".app-tests.schema.json"

	// FakesListening is the hand-over file the runner writes in a group's control folder once its fakes listen.
	FakesListening = "fakes-listening.json"
	// AppStarted is the hand-over file studioctl writes there once the app runs; the runner waits for it.
	AppStarted = "app-started"

	hostGateway = "host-gateway"
)

// RunnerSpec is everything a group's runner container depends on.
type RunnerSpec struct {
	// Labels mark the container (the localtest-v2 label, so the stack's teardown removes a leftover one).
	Labels map[string]string
	// Image is the runner image.
	Image string
	// AppID is the app's org/app.
	AppID string
	// AppRoot is the app's checkout on the host.
	AppRoot string
	// ResultsDir is the results folder on the host.
	ResultsDir string
	// Origin is the stack's public origin, http://<host>:<port>.
	Origin string
	// Network is the stack's network.
	Network string
	// User and UsernsMode run the container as the developer, who owns the results (stack.RuntimeUser).
	User       string
	UsernsMode string
	// Hosts are the public host and its subdomains, which resolve to the host gateway in the container, where the
	// front door publishes the public port, as in every container of the stack.
	Hosts []string
	// Group is the tests and fakes the container runs.
	Group Group
	// Index numbers the group from 1, for its report and control folder.
	Index int
	// TimeoutSeconds is the runner's wait per step (--timeout), or zero for its default.
	TimeoutSeconds int
	// InNetwork is set for an app in a container on the stack's network; otherwise the app runs on the host and each
	// fake's port is published on a free loopback port.
	InNetwork bool
	// IgnoreHTTPSErrors passes --ignore-https-errors (a TLS-intercepting proxy whose CA the image's Chromium lacks).
	IgnoreHTTPSErrors bool
}

var errTestOutsideMounts = errors.New("cannot mount the test")

// ContainerName is the runner container's name for an app.
func ContainerName(appID string) string {
	return containerPrefix + strings.ReplaceAll(appID, "/", "-")
}

// LockFile is the file a run of app test holds locked for its whole length, below studioctl's home: one run per app at
// a time, since its runner's container name and alias are the app's (different apps run side by side).
func LockFile(home, appID string) string {
	return filepath.Join(home, "app-test", strings.ReplaceAll(appID, "/", "-")+".lock")
}

// Alias is the runner's alias on the stack's network for an app.
func Alias(appID string) string {
	return aliasPrefix + strings.ReplaceAll(appID, "/", "-")
}

// ControlDir is a group's control folder on the host.
func ControlDir(resultsDir string, index int) string {
	return filepath.Join(resultsDir, ".control-"+strconv.Itoa(index))
}

// ReportFile is a group's report on the host.
func ReportFile(resultsDir string, index int) string {
	return filepath.Join(resultsDir, reportName(index))
}

// SchemaOutFile is where the runner writes the per-app schema, on the host.
func SchemaOutFile(resultsDir string) string {
	return filepath.Join(resultsDir, schemaOut)
}

func reportName(index int) string {
	return "report-" + strconv.Itoa(index) + ".json"
}

// ContainerConfig is a group's runner container: on the stack's network under the app's alias, the public host names
// at the host gateway, the app read-only at /work, test folders outside the app read-only below /tests, the results
// folder writable at /results, and for an app on the host each fake's port published on a free loopback port.
func ContainerConfig(spec RunnerSpec) (types.ContainerConfig, error) {
	mounts := []types.VolumeMount{bind(spec.AppRoot, appMount, true), bind(spec.ResultsDir, ResultsMount, false)}
	external := map[string]string{}
	testPaths := make([]string, 0, len(spec.Group.Tests))
	for _, t := range spec.Group.Tests {
		p, mount, err := containerPath(spec.AppRoot, t.Path, external)
		if err != nil {
			return types.ContainerConfig{}, err
		}
		if mount != nil {
			mounts = append(mounts, *mount)
		}
		testPaths = append(testPaths, p)
	}
	hosts := make([]string, 0, len(spec.Hosts))
	for _, h := range spec.Hosts {
		hosts = append(hosts, h+":"+hostGateway)
	}
	var ports []types.PortMapping
	if !spec.InNetwork {
		for _, f := range spec.Group.Fakes {
			ports = append(ports, types.PortMapping{
				HostIP: loopback, HostPort: "", ContainerPort: strconv.Itoa(f.Port), Protocol: "tcp",
			})
		}
	}
	return types.ContainerConfig{
		Labels:         spec.Labels,
		HealthCheck:    nil,
		Name:           ContainerName(spec.AppID),
		Image:          spec.Image,
		User:           spec.User,
		UsernsMode:     spec.UsernsMode,
		RestartPolicy:  "",
		ExtraHosts:     hosts,
		NetworkAliases: []string{Alias(spec.AppID)},
		Volumes:        mounts,
		Networks:       []string{spec.Network},
		Ports:          ports,
		// Chromium and Node want a writable home; the developer's uid has none in the image.
		Env:     []string{"HOME=/tmp"},
		Command: runnerArgs(spec, testPaths),
		CapAdd:  nil,
		Detach:  true,
	}, nil
}

// runnerArgs is the runner's command line: test the app studioctl starts (--app-running), serve the group's fakes on
// their ports, hand over through the control folder, results and the per-app schema in the results folder.
func runnerArgs(spec RunnerSpec, testPaths []string) []string {
	args := append([]string{"run"}, testPaths...)
	args = append(args,
		"--app-running",
		"--app-dir", appMount,
		"--base-url", spec.Origin,
		"--fakes-listen", "0.0.0.0",
	)
	for _, f := range spec.Group.Fakes {
		args = append(args, "--fake-port", f.Name+"="+strconv.Itoa(f.Port))
	}
	args = append(args,
		"--control-dir", path.Join(ResultsMount, ".control-"+strconv.Itoa(spec.Index)),
		"--artifacts", ResultsMount,
		"--report", path.Join(ResultsMount, reportName(spec.Index)),
		"--schema-out", path.Join(ResultsMount, schemaOut),
	)
	if spec.TimeoutSeconds > 0 {
		args = append(args, "--timeout", strconv.Itoa(spec.TimeoutSeconds))
	}
	if spec.IgnoreHTTPSErrors {
		args = append(args, "--ignore-https-errors")
	}
	return args
}

// containerPath is a test file's path in the container: below /work when it is in the app, otherwise below its
// folder's mount in /tests (external: host folder to container folder, shared by the group's tests).
func containerPath(appRoot, file string, external map[string]string) (string, *types.VolumeMount, error) {
	if rel, err := filepath.Rel(appRoot, file); err == nil && !outside(rel) {
		return path.Join(appMount, filepath.ToSlash(rel)), nil, nil
	}
	dir := filepath.Dir(file)
	if dir == file {
		return "", nil, fmt.Errorf("%w %s", errTestOutsideMounts, file)
	}
	if mounted, ok := external[dir]; ok {
		return path.Join(mounted, filepath.Base(file)), nil, nil
	}
	mounted := path.Join(testsMount, strconv.Itoa(len(external)+1))
	external[dir] = mounted
	m := bind(dir, mounted, true)
	return path.Join(mounted, filepath.Base(file)), &m, nil
}

// outside reports a relative path that leaves its base.
func outside(rel string) bool {
	return rel == ".." || strings.HasPrefix(rel, ".."+string(os.PathSeparator))
}

func bind(host, container string, readOnly bool) types.VolumeMount {
	return types.VolumeMount{
		HostPath:       host,
		ContainerPath:  container,
		Type:           types.VolumeMountTypeBind,
		SELinuxRelabel: types.SELinuxRelabelNone,
		Options:        "",
		ReadOnly:       readOnly,
	}
}

// PublishedPorts is the host port of each published container port (an app on the host reaches the fakes there).
func PublishedPorts(ports []types.PublishedPort) map[int]int {
	out := map[int]int{}
	for _, p := range ports {
		c, errC := strconv.Atoi(strings.TrimSuffix(p.ContainerPort, "/tcp"))
		h, errH := strconv.Atoi(p.HostPort)
		if errC == nil && errH == nil && h > 0 {
			out[c] = h
		}
	}
	return out
}
