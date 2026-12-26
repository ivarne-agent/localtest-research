package app

import (
	"bytes"
	"cmp"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
	"altinn.studio/studioctl/internal/localtestv2/manifest"
)

// envUpdateGolden regenerates the golden file: STUDIOCTL_UPDATE_GOLDEN=1 go test ./internal/cmd/app/.
const envUpdateGolden = "STUDIOCTL_UPDATE_GOLDEN"

//nolint:gochecknoglobals // A test fixture path.
var appEnvGoldenPath = filepath.Join("testdata", "app-environment.golden.json")

// goldenAppEnv is the snapshot of the configuration an app is started with, for the option combinations the run tests
// cover: Cases are the setup v8 apps have (an environment), RuntimeVersionCases a v9 app's (runtime version 9: an
// environment and the runtime directory's configuration files). The Aspire package
// (https://github.com/ivarne-agent/localtest-research/tree/main/localtest/aspire/Altinn.App.Aspire) compares its own app
// configuration against the case it names.
type goldenAppEnv struct {
	Cases               []goldenAppEnvCase `json:"cases"`
	RuntimeVersionCases []goldenAppEnvCase `json:"runtimeVersionCases"`
}

type goldenAppEnvCase struct {
	Environment map[string]string `json:"environment"`
	// RuntimeConfiguration is a runtime version case's runtime directory: each configuration file's contents, by name.
	RuntimeConfiguration    map[string]map[string]any `json:"runtimeConfiguration,omitempty"`
	Name                    string                    `json:"name"`
	KestrelURL              string                    `json:"kestrelUrl"`
	IngressPort             string                    `json:"ingressPort"`
	PublicHost              string                    `json:"publicHost,omitempty"`
	AppFrontendAssetBaseURL string                    `json:"appFrontendAssetBaseUrl"`
	SecretsDir              string                    `json:"secretsDir"`
	KeysDir                 string                    `json:"keysDir"`
	// OTLPEndpoint is the stack's OTLP receiver as the app reaches it (localtestv2.State.AppOTLPEndpoint), set when
	// localtest-v2 runs one: the monitoring group's collector or minimal mode's otel-files.
	OTLPEndpoint string `json:"otlpEndpoint,omitempty"`
	// RuntimeDir is a runtime version case's runtime directory as the app sees it.
	RuntimeDir string        `json:"runtimeDir,omitempty"`
	Signing    goldenSigning `json:"signing"`
	Current    []string      `json:"current"`
	// Arbeidsflate is set when localtest-v2 runs the arbeidsflate group.
	Arbeidsflate bool `json:"arbeidsflate,omitempty"`
	// AccessManagement is set when localtest-v2 runs the access-management group (the Access Management GUI).
	AccessManagement bool `json:"accessManagement,omitempty"`
	// LibraryFromSource is set for a runtime version case whose app builds the library from source, and serves no app
	// frontend of its own (appFrontendOf).
	LibraryFromSource bool `json:"libraryFromSource,omitempty"`
}

// goldenSigning is a case's certificate, as the runner finds it. Empty for a run without localtest-v2.
//
//nolint:tagliatelle // The snapshot's field names are the Go field names of the code that wrote it first.
type goldenSigning struct {
	FullPath   string `json:"FullPath"`
	KeysFolder string `json:"KeysFolder"`
	FileName   string `json:"FileName"`
}

// stackRun is the case's run against localtest-v2: set exactly when the case has a certificate, as the runner finds
// one exactly when that runtime runs.
func (c goldenAppEnvCase) stackRun() *stackRun {
	if c.Signing.FullPath == "" {
		return nil
	}
	return &stackRun{
		signing: accessTokenSigning{
			FullPath: c.Signing.FullPath, KeysFolder: c.Signing.KeysFolder, FileName: c.Signing.FileName,
		},
		arbeidsflate:     c.Arbeidsflate,
		accessManagement: c.AccessManagement,
		otlpEndpoint:     c.OTLPEndpoint,
		appFrontend:      manifest.MustDefault().AppFrontend.AssetBaseURL(),
	}
}

// otlpEndpoint is the endpoint the runner gives the app's setup (runEnv): the stack's receiver while localtest-v2
// runs, and otherwise the localtest runtime's collector, which no case runs.
func (c goldenAppEnvCase) otlpEndpoint() string {
	if run := c.stackRun(); run != nil {
		return run.otlpEndpoint
	}
	return ""
}

// The stack's OTLP receiver as an app reaches it: on the host its loopback port, in a container on the stack's
// network the receiver's own address (the monitoring group's collector, or minimal mode's otel-files).
const (
	goldenReceiverOnHost     = "http://127.0.0.1:4317"
	goldenCollectorInNetwork = "http://otel-collector:4317"
	goldenFilesInNetwork     = "http://otel-files:4317"
)

func (c goldenAppEnvCase) topology() envtopology.Local {
	return envtopology.NewLocalAt(c.PublicHost, c.IngressPort)
}

const (
	goldenSecretsDir = "/home/dev/.altinn-studio/apps/ttd/testapp/secrets"
	goldenRuntimeDir = "/home/dev/.altinn-studio/apps/ttd/testapp"
	goldenKeysDir    = "/home/dev/.altinn-studio/apps/ttd/testapp/keys"
	goldenCertDir    = "/home/dev/.altinn-studio/localtest-v2/certs"
	goldenAppID      = "ttd/testapp"
)

// goldenRuntimeVersionCases are a v9 app's runs, runtime version 9. The signing certificate is only the marker of a
// run against localtest-v2 here (a v9 app signs no platform access token): stackRun is set exactly when it is.
func goldenRuntimeVersionCases() []goldenAppEnvCase {
	stack := goldenSigning{
		FullPath:   goldenCertDir + "/localtest-accesstoken.pfx",
		KeysFolder: "/../../.altinn-studio/localtest-v2/certs/",
		FileName:   "localtest-accesstoken.pfx",
	}
	inherited := []string{
		"ASPNETCORE_ENVIRONMENT=Staging",
		"PlatformSettings__ApiStorageEndpoint=http://storage.example/api/v1/",
		"OTEL_EXPORTER_OTLP_ENDPOINT=http://collector:4317",
		"PlatformFrontendSettings__ArbeidsflateInboxUrl=",
	}
	native := func(c goldenAppEnvCase) goldenAppEnvCase {
		c.KestrelURL, c.IngressPort, c.SecretsDir = "http://127.0.0.1:5005", cmp.Or(
			c.IngressPort,
			"8000",
		), goldenSecretsDir
		c.RuntimeDir, c.KeysDir = goldenRuntimeDir, goldenKeysDir
		return c
	}
	onStack := func(c goldenAppEnvCase) goldenAppEnvCase {
		c = native(c)
		c.KestrelURL, c.Signing = "http://0.0.0.0:5005", stack
		return c
	}
	container := func(c goldenAppEnvCase) goldenAppEnvCase {
		c.KestrelURL, c.IngressPort, c.SecretsDir = "http://0.0.0.0:5005", "8000", "/mnt/app-secrets"
		c.RuntimeDir, c.KeysDir = ContainerRuntimeDir, ContainerKeysDir
		c.Signing = goldenSigning{
			FullPath:   containerCertificateDir + "/localtest-accesstoken.pfx",
			KeysFolder: containerCertificateDir + "/",
			FileName:   "localtest-accesstoken.pfx",
		}
		return c
	}
	return []goldenAppEnvCase{
		native(goldenAppEnvCase{Name: "native"}),
		native(goldenAppEnvCase{Name: "native-inherited", Current: inherited}),
		onStack(goldenAppEnvCase{Name: "native-localtest-v2"}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-custom-origin", IngressPort: "18000", PublicHost: "origin.test",
		}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-access-management", Arbeidsflate: true, AccessManagement: true,
		}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-frontend-option", AppFrontendAssetBaseURL: "http://localhost:8080/",
			Current: inherited,
		}),
		container(goldenAppEnvCase{Name: "container-localtest-v2"}),
		onStack(goldenAppEnvCase{Name: "native-localtest-v2-receiver", OTLPEndpoint: goldenReceiverOnHost}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-receiver-inherited", OTLPEndpoint: goldenReceiverOnHost, Current: inherited,
		}),
		container(goldenAppEnvCase{Name: "container-localtest-v2-receiver", OTLPEndpoint: goldenCollectorInNetwork}),
		native(goldenAppEnvCase{Name: "native-library-source", LibraryFromSource: true}),
		onStack(goldenAppEnvCase{Name: "native-localtest-v2-library-source", LibraryFromSource: true}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-library-source-custom-origin", IngressPort: "18000", PublicHost: "origin.test",
			LibraryFromSource: true,
		}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-library-source-shell", LibraryFromSource: true,
			Current: []string{"AppSettings__AppFrontendAssetBaseUrl=http://localhost:5173"},
		}),
		onStack(goldenAppEnvCase{
			Name: "native-localtest-v2-library-source-frontend-option", LibraryFromSource: true,
			AppFrontendAssetBaseURL: "http://localhost:8080/",
		}),
		container(goldenAppEnvCase{Name: "container-localtest-v2-library-source", LibraryFromSource: true}),
	}
}

func goldenAppEnvCases() []goldenAppEnvCase {
	native := goldenSigning{
		FullPath:   goldenCertDir + "/localtest-accesstoken.pfx",
		KeysFolder: "/../../.altinn-studio/localtest-v2/certs/",
		FileName:   "localtest-accesstoken.pfx",
	}
	// An app container on the localtest-v2 network (onStackNetwork) finds the certificate where the components do.
	container := goldenSigning{
		FullPath:   containerCertificateDir + "/localtest-accesstoken.pfx",
		KeysFolder: containerCertificateDir + "/",
		FileName:   "localtest-accesstoken.pfx",
	}
	inherited := []string{
		"PATH=/usr/bin",
		"ASPNETCORE_ENVIRONMENT=Staging",
		"STUDIOCTL_APP_RUN=0",
		"RUNTIME_APP_SECRETS_DIR=/elsewhere",
		"RUNTIME_APP_SECRETS_APPCODES_FILENAME=other.json",
		"PlatformSettings__ApiStorageEndpoint=http://storage.example/api/v1/",
		"AccessTokenSettings__AccessTokenSigningKeysFolder=/mine/",
		"AppSettings__AppFrontendAssetBaseUrl=http://localhost:5173",
		"Kestrel__EndPoints__Http__Url=http://127.0.0.1:6000",
		"OTEL_EXPORTER_OTLP_ENDPOINT=http://collector:4317",
		"PlatformFrontendSettings__ArbeidsflateInboxUrl=",
		"PATH=/second/value/ignored",
		"malformed",
		"=no-key",
	}
	return []goldenAppEnvCase{
		{Name: "native", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000", SecretsDir: goldenSecretsDir},
		{
			Name: "native-localtest-v2", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native,
		},
		{
			Name: "native-inherited", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native, Current: inherited,
		},
		{
			Name: "native-frontend-option", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			AppFrontendAssetBaseURL: "http://localhost:8080/", SecretsDir: goldenSecretsDir, Current: inherited,
		},
		{
			Name: "native-ingress-80", KestrelURL: "http://127.0.0.1:5005", IngressPort: "80",
			SecretsDir: goldenSecretsDir, Signing: native,
		},
		{
			Name: "native-localtest-v2-custom-origin", KestrelURL: "http://127.0.0.1:5005", IngressPort: "18000",
			PublicHost: "origin.test", SecretsDir: goldenSecretsDir, Signing: native,
		},
		{
			Name: "native-localtest-v2-arbeidsflate", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native, Arbeidsflate: true,
		},
		{
			Name: "native-localtest-v2-custom-origin-arbeidsflate", KestrelURL: "http://127.0.0.1:5005",
			IngressPort: "18000", PublicHost: "origin.test", SecretsDir: goldenSecretsDir, Signing: native,
			Arbeidsflate: true,
		},
		{
			Name: "native-localtest-v2-access-management", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native, Arbeidsflate: true, AccessManagement: true,
		},
		{
			Name: "native-localtest-v2-custom-origin-access-management", KestrelURL: "http://127.0.0.1:5005",
			IngressPort: "18000", PublicHost: "origin.test", SecretsDir: goldenSecretsDir, Signing: native,
			AccessManagement: true,
		},
		{
			Name: "container", KestrelURL: "http://0.0.0.0:5005", IngressPort: "8000", SecretsDir: "/mnt/app-secrets",
			KeysDir: ContainerKeysDir, Signing: container,
		},
		{
			Name: "container-arbeidsflate", KestrelURL: "http://0.0.0.0:5005", IngressPort: "8000",
			SecretsDir: "/mnt/app-secrets", KeysDir: ContainerKeysDir, Signing: container, Arbeidsflate: true,
		},
		{
			Name:        "container-localtest",
			KestrelURL:  "http://*:5005",
			IngressPort: "8000",
			SecretsDir:  "/mnt/app-secrets",
			KeysDir:     ContainerKeysDir,
		},
		{
			Name: "container-frontend-option", KestrelURL: "http://*:5005", IngressPort: "8000",
			AppFrontendAssetBaseURL: "http://localhost:8080/", SecretsDir: "/mnt/app-secrets",
		},
		{
			Name: "native-localtest-v2-receiver", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native, OTLPEndpoint: goldenReceiverOnHost,
		},
		{
			Name: "native-localtest-v2-custom-origin-receiver", KestrelURL: "http://127.0.0.1:5005",
			IngressPort: "18000", PublicHost: "origin.test", SecretsDir: goldenSecretsDir, Signing: native,
			OTLPEndpoint: goldenReceiverOnHost,
		},
		{
			Name: "native-localtest-v2-receiver-inherited", KestrelURL: "http://127.0.0.1:5005", IngressPort: "8000",
			SecretsDir: goldenSecretsDir, Signing: native, Current: inherited, OTLPEndpoint: goldenReceiverOnHost,
		},
		{
			Name: "container-receiver", KestrelURL: "http://0.0.0.0:5005", IngressPort: "8000",
			SecretsDir: "/mnt/app-secrets", KeysDir: ContainerKeysDir, Signing: container,
			OTLPEndpoint: goldenFilesInNetwork,
		},
	}
}

func goldenEnvironment(t *testing.T, name string, entries []string) map[string]string {
	t.Helper()
	env := make(map[string]string, len(entries))
	for _, entry := range entries {
		key, value, _ := strings.Cut(entry, "=")
		if _, dup := env[key]; dup {
			t.Fatalf("%s: %s twice", name, key)
		}
		env[key] = value
	}
	return env
}

func TestTheAppEnvironmentMatchesTheGoldenFile(t *testing.T) {
	t.Parallel()
	got := goldenAppEnv{Cases: goldenAppEnvCases(), RuntimeVersionCases: goldenRuntimeVersionCases()}
	for i, c := range got.Cases {
		entries := newAppRunEnv(
			c.Current,
			c.KestrelURL,
			c.topology(),
			c.AppFrontendAssetBaseURL,
			c.SecretsDir,
			c.KeysDir,
			c.otlpEndpoint(),
			c.stackRun(),
			goldenAppID,
		)
		if c.Signing.FullPath != "" && c.Signing.FileName != localtestv2.CertificateFileName {
			t.Fatalf("%s: the certificate file name is not the runtime's", c.Name)
		}
		got.Cases[i].Environment = goldenEnvironment(t, c.Name, entries)
	}
	versionSetup, err := RuntimeVersionSetup(9).Find()
	if err != nil {
		t.Fatal(err)
	}
	for i, c := range got.RuntimeVersionCases {
		setup := RuntimeVersionSetup(9)
		setup.LibraryFromSource = c.LibraryFromSource
		frontend := appFrontendOf(c.Current, c.AppFrontendAssetBaseURL, setup, c.stackRun())
		values := localPlatformValues(c.Current, c.topology(), frontend, c.stackRun(), goldenAppID)
		got.RuntimeVersionCases[i].RuntimeConfiguration = runtimeConfiguration(versionSetup, values)
		entries, envErr := newRuntimeVersionRunEnv(c.Current, versionSetup, goldenAppID, localChoices{
			runtimeDir:   c.RuntimeDir,
			keysDir:      c.KeysDir,
			otlpEndpoint: c.otlpEndpoint(),
			kestrelURL:   c.KestrelURL,
			fakes:        stackFakes(c.topology(), c.stackRun()),
		})
		if envErr != nil {
			t.Fatalf("%s: %v", c.Name, envErr)
		}
		got.RuntimeVersionCases[i].Environment = goldenEnvironment(t, c.Name, entries)
	}
	data, err := json.MarshalIndent(got, "", "  ")
	if err != nil {
		t.Fatal(err)
	}
	data = append(data, '\n')

	if os.Getenv(envUpdateGolden) != "" {
		if writeErr := os.WriteFile(appEnvGoldenPath, data, 0o600); writeErr != nil {
			t.Fatal(writeErr)
		}
		return
	}
	want, err := os.ReadFile(appEnvGoldenPath)
	if err != nil {
		t.Fatalf("read %s (regenerate with %s=1): %v", appEnvGoldenPath, envUpdateGolden, err)
	}
	if !bytes.Equal(want, data) {
		t.Errorf(
			"the app environment differs from %s; review, then regenerate with %s=1 go test ./internal/cmd/app/:\n%s",
			appEnvGoldenPath, envUpdateGolden, data,
		)
	}
}
