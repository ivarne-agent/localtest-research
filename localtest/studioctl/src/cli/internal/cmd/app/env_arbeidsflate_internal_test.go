package app

import (
	"context"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"testing"

	"altinn.studio/devenv/pkg/container"
	"altinn.studio/devenv/pkg/container/mock"
	"altinn.studio/devenv/pkg/container/types"
	containerbackend "altinn.studio/devenv/pkg/resource/executor/container"
	"altinn.studio/studioctl/internal/config"
	"altinn.studio/studioctl/internal/envtopology"
	"altinn.studio/studioctl/internal/localtestv2"
)

const arbeidsflateLinkPrefix = "PlatformFrontendSettings__Arbeidsflate"

func arbeidsflateLinks(signing *stackRun) []string {
	var links []string
	entries := newAppRunEnv(
		nil,
		"http://127.0.0.1:5005",
		envtopology.NewLocal("8000"),
		"",
		goldenSecretsDir,
		"",
		"",
		signing,
	)
	for _, entry := range entries {
		if strings.HasPrefix(entry, arbeidsflateLinkPrefix) {
			links = append(links, entry)
		}
	}
	return links
}

// Without the arbeidsflate group, minimal mode included, the inbox link goes to the front door's Home and the others
// stay unset. With it, all four go to the local Arbeidsflate. A run without localtest-v2 sets only the inbox link, to
// localtest's start page.
func TestTheArbeidsflateLinksFollowTheArbeidsflateGroup(t *testing.T) {
	t.Parallel()
	signing := stackRun{
		signing: accessTokenSigning{
			FullPath:   goldenCertDir + "/" + localtestv2.CertificateFileName,
			KeysFolder: "/certs/",
			FileName:   localtestv2.CertificateFileName,
		},
		arbeidsflate: false,
	}
	want := []string{"PlatformFrontendSettings__ArbeidsflateInboxUrl=http://local.altinn.cloud:8000/"}
	if links := arbeidsflateLinks(&signing); !slices.Equal(links, want) {
		t.Fatalf("without the group: %v, want %v", links, want)
	}
	signing.arbeidsflate = true
	want = []string{
		"PlatformFrontendSettings__ArbeidsflateDialogUrl=http://af.local.altinn.cloud:8000/inbox/{dialogId}",
		"PlatformFrontendSettings__ArbeidsflateInboxUrl=http://af.local.altinn.cloud:8000/",
		"PlatformFrontendSettings__ArbeidsflatePartiesUrl=http://af.local.altinn.cloud:8000/profile/parties",
		"PlatformFrontendSettings__ArbeidsflateProfileUrl=http://af.local.altinn.cloud:8000/profile",
	}
	if links := arbeidsflateLinks(&signing); !slices.Equal(links, want) {
		t.Fatalf("with the group: %v, want %v", links, want)
	}
	want = []string{
		"PlatformFrontendSettings__ArbeidsflateInboxUrl=" + envtopology.NewLocal("8000").LocaltestURL() + "/",
	}
	if links := arbeidsflateLinks(nil); !slices.Equal(links, want) {
		t.Fatalf("without localtest-v2: %v, want %v", links, want)
	}
}

// The stack run carries the arbeidsflate, access-management and platform-proxy groups from the state.
func TestTheStackRunCarriesTheGroupsFromTheState(t *testing.T) {
	t.Parallel()
	for _, tc := range []struct {
		groups               []string
		minimal              bool
		want                 bool
		wantAccessManagement bool
		wantPlatformProxy    bool
	}{
		{groups: nil, minimal: false},
		{groups: nil, minimal: true},
		{groups: []string{"dialogporten", "receipt"}, minimal: false},
		{groups: []string{"arbeidsflate", "dialogporten"}, minimal: false, want: true},
		{groups: []string{"access-management"}, minimal: false, wantAccessManagement: true},
		{groups: []string{"platform-proxy"}, minimal: false, wantPlatformProxy: true},
		{groups: []string{"platform-proxy"}, minimal: true},
	} {
		cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir()}
		if err := localtestv2.WriteState(cfg, localtestv2.State{
			CertificateDir: localtestv2.CertificateDir(cfg),
			Groups:         tc.groups,
			Dev:            nil,
			LatestImages:   false,
			Minimal:        tc.minimal,
		}); err != nil {
			t.Fatal(err)
		}
		signing, err := NewService(cfg, WithContainerClient(localtestV2Containers(true))).
			nativeStackRun(t.Context(), t.TempDir())
		if err != nil {
			t.Fatal(err)
		}
		if signing == nil || signing.arbeidsflate != tc.want || signing.accessManagement != tc.wantAccessManagement ||
			signing.platformProxy != tc.wantPlatformProxy {
			t.Fatalf(
				"groups %v, minimal %v: stack run %+v, want arbeidsflate %v, accessManagement %v, platformProxy %v",
				tc.groups,
				tc.minimal,
				signing,
				tc.want,
				tc.wantAccessManagement,
				tc.wantPlatformProxy,
			)
		}
	}
}

// A state file whose containers are gone (a reboot, a docker rm) gives a process run no certificate.
func TestAStateFileWithoutContainersGivesNoSigning(t *testing.T) {
	t.Parallel()
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir()}
	if err := localtestv2.WriteState(
		cfg,
		localtestv2.State{CertificateDir: localtestv2.CertificateDir(cfg)},
	); err != nil {
		t.Fatal(err)
	}
	signing, err := NewService(cfg, WithContainerClient(localtestV2Containers(false))).
		nativeStackRun(t.Context(), t.TempDir())
	if err != nil || signing != nil {
		t.Fatalf("signing %+v, %v, want none", signing, err)
	}
}

// localtestV2Containers is a container runtime where a localtest-v2 container runs or none does.
func localtestV2Containers(running bool) localtestv2.ContainerClientFunc {
	return func(context.Context) (container.ContainerClient, error) {
		client := mock.New()
		client.ListContainersFunc = func(_ context.Context, filter types.ContainerListFilter) ([]types.ContainerInfo, error) {
			if !running || filter.Labels[containerbackend.GraphIDLabel] != localtestv2.GraphID {
				return nil, nil
			}
			return []types.ContainerInfo{
				{Name: "localtest-v2-localtest", State: types.ContainerState{Running: true}},
			}, nil
		}
		return client, nil
	}
}

// Every localtest-v2 run gets the platform's logout as the app frontend's logout link, with or without the
// arbeidsflate group. A run without localtest-v2 gets localtest's start page instead.
func TestALocaltestV2RunLinksLogoutToThePlatformLogout(t *testing.T) {
	t.Parallel()
	const want = "PlatformFrontendSettings__LogoutUrl=http://local.altinn.cloud:8000/authentication/api/v1/logout"
	certificate := accessTokenSigning{FullPath: goldenCertDir + "/" + localtestv2.CertificateFileName}
	for _, signing := range []*stackRun{
		{signing: certificate, arbeidsflate: false},
		{signing: certificate, arbeidsflate: true},
		nil,
	} {
		entries := newAppRunEnv(
			nil,
			"http://127.0.0.1:5005",
			envtopology.NewLocal("8000"),
			"",
			goldenSecretsDir,
			"",
			"",
			signing,
		)
		got := slices.Contains(entries, want)
		if got != (signing != nil) {
			t.Fatalf("signing %+v: logout link set %v, want %v", signing, got, signing != nil)
		}
	}
}

// app-lib 8 concatenates the parent of its working directory, the App/ folder as the operating system gives it with
// every symbolic link resolved, and the KeysFolder: an app checkout and a studioctl home reached through symbolic links
// must still lead from there to the certificate.
func TestTheKeysFolderClimbsFromThePhysicalAppRoot(t *testing.T) {
	t.Parallel()
	base, err := filepath.EvalSymlinks(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	certificateDir := filepath.Join(base, "real", "home", "certs")
	appRoot := filepath.Join(base, "deep", "checkout", "apps", "testapp")
	for _, dir := range []string{certificateDir, appRoot} {
		if mkdirErr := os.MkdirAll(dir, 0o700); mkdirErr != nil {
			t.Fatal(mkdirErr)
		}
	}
	homeLink, appLink := filepath.Join(base, "home-link"), filepath.Join(base, "app-link")
	if linkErr := os.Symlink(filepath.Join(base, "real", "home"), homeLink); linkErr != nil {
		t.Skipf("no symlinks here: %v", linkErr)
	}
	if linkErr := os.Symlink(appRoot, appLink); linkErr != nil {
		t.Fatal(linkErr)
	}
	cfg := &config.Config{Home: t.TempDir(), DataDir: t.TempDir()}
	state := localtestv2.State{CertificateDir: filepath.Join(homeLink, "certs")}
	if stateErr := localtestv2.WriteState(cfg, state); stateErr != nil {
		t.Fatal(stateErr)
	}

	run, err := NewService(cfg, WithContainerClient(localtestV2Containers(true))).nativeStackRun(t.Context(), appLink)
	if err != nil || run == nil {
		t.Fatalf("nativeStackRun() = %+v, %v", run, err)
	}
	if got := filepath.Clean(appRoot + run.signing.KeysFolder); got != certificateDir {
		t.Fatalf("app root + KeysFolder %q = %s, want %s", run.signing.KeysFolder, got, certificateDir)
	}
	if want := filepath.Join(certificateDir, localtestv2.CertificateFileName); run.signing.FullPath != want {
		t.Fatalf("FullPath = %s, want %s", run.signing.FullPath, want)
	}
}
