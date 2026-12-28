package app

import (
	"errors"
	"fmt"
	"sort"
	"strings"

	"altinn.studio/studioctl/internal/appsecrets"
	"altinn.studio/studioctl/internal/envtopology"
)

// EnvKeysDirectory is the environment variable the app libraries read their data-protection keys
// directory from.
const EnvKeysDirectory = "ALTINN_KEYS_DIRECTORY"

// Variables studioctl sets on every run, whatever the setup: that studioctl started the app, and where it listens.
const (
	envAppRun     = "STUDIOCTL_APP_RUN"
	envKestrelURL = "Kestrel__EndPoints__Http__Url"
)

type appEnv struct {
	values map[string]string
}

// stackRun is what a run against the localtest-v2 environment adds to an app's configuration, read from the running
// environment. nil is a run against the localtest runtime, or with no environment running.
type stackRun struct {
	// signing is for app-lib 8 only (newAppRunEnv), see accessTokenSigning.
	signing accessTokenSigning
	// serviceOwner is the service owner the stack serves (env up --service-owner); only its apps run against it.
	serviceOwner string
	// otlpEndpoint is the stack's OTLP/gRPC receiver as the app reaches it (localtestv2.State.AppOTLPEndpoint), and ""
	// while the stack runs none. It replaces the localtest runtime's collector for a run against localtest-v2.
	otlpEndpoint string
	// appFrontend is the manifest's published app frontend (manifest.AppFrontend), for an app that serves none of its
	// own (appFrontendOf).
	appFrontend string
	// arbeidsflate is set while localtest-v2 runs the arbeidsflate group, the local Arbeidsflate the inbox links go to.
	arbeidsflate bool
	// accessManagement is set while localtest-v2 runs the access-management group, the Access Management GUI (am.ui)
	// the party switch and the access management link go to.
	accessManagement bool
	// minimal is set while the stack runs in minimal mode, for the command in checkServiceOwner's message.
	minimal bool
}

// errOtherServiceOwner is an app of another org than the stack's service owner.
var errOtherServiceOwner = errors.New("the app's org is not the stack's service owner")

// checkServiceOwner refuses to run an app of another org than the service owner the stack serves: a stack serves one
// service owner, as a runtime cluster does, and its platform proxy signs for that owner's apps only (the owner,
// 2026-12-26: "Go with one configurable org per stack, default ttd"). Against the localtest runtime (stack nil) every
// app runs. The front door's proxy route answers the same in a problem document for an app that reaches it otherwise.
func checkServiceOwner(appID string, stack *stackRun) error {
	if stack == nil || stack.serviceOwner == "" {
		return nil
	}
	org, _, _ := strings.Cut(appID, "/")
	if strings.EqualFold(org, stack.serviceOwner) {
		return nil
	}
	minimal := ""
	if stack.minimal {
		minimal = " --minimal"
	}
	return fmt.Errorf(
		"%w: %s is an app of %s, and the localtest-v2 stack serves the service owner %s. A stack serves one service "+
			"owner, as a runtime cluster does: its platform proxy signs for that owner's apps only. Start the stack for "+
			"%s with: studioctl env up -r localtest-v2%s --service-owner %s",
		errOtherServiceOwner, appID, org, stack.serviceOwner, strings.ToLower(org), minimal, strings.ToLower(org),
	)
}

// v8 compatibility: accessTokenSigning is the certificate an app-lib 8 app signs its platform access tokens with;
// the v9 libraries sign none (altinn-studio#22656), the platform proxy adds them. The localtest runtime never checked
// those tokens, so a run against it has none. The localtest-v2 components validate them, so a v8 app's run against
// that runtime gets the shared test certificate. app-lib 8 is on Altinn.Common.AccessTokenClient 1.1.5, which
// concatenates the parent of the working directory, KeysFolder and FileName without separators, so KeysFolder is a
// path that resolves from there; FullPath is for the clients that open it directly.
type accessTokenSigning struct {
	FullPath   string
	KeysFolder string
	FileName   string
}

// altinn3LibraryEndpoint is where apps read the shared code lists and texts from, in every environment.
const altinn3LibraryEndpoint = "https://studioprodsc.blob.core.windows.net/studioprodsharedcontentcontainer/"

// The variables that make an app export its telemetry over OTLP.
const (
	envOTLPEndpoint = "OTEL_EXPORTER_OTLP_ENDPOINT"
	// envMetricExportInterval makes the app export metrics every 15 s, as deployed apps and our own services do,
	// which Grafana's queries assume. The SDK's default is 60 s.
	envMetricExportInterval = "OTEL_METRIC_EXPORT_INTERVAL"
	metricExportInterval    = "15000"
	// envUseOpenTelemetry turns OpenTelemetry on in v8 apps, which use Application Insights otherwise, and
	// envUseOpenTelemetryCollector makes them export over OTLP even when they have an Application Insights connection
	// string. v9 apps always export over OTLP and ignore both.
	envUseOpenTelemetry          = "AppSettings__UseOpenTelemetry"
	envUseOpenTelemetryCollector = "AppSettings__UseOpenTelemetryCollector"
)

// newAppRunEnv builds the environment an app without a runtime version is started with: the setup v8 apps have.
// secretsDir is required - every run is given a secrets directory, and the caller has created it by now; keysDir is
// set only where studioctl decides where the data-protection keys go. otlpEndpoint is the environment's collector
// while it runs, and empty otherwise. stack is set while localtest-v2 runs. appID is the app's org/app, whose route
// on the front door its platform APIs go through against localtest-v2 (platformAPIBase), as a v9 app's do.
func newAppRunEnv(
	current []string,
	kestrelURL string,
	topology envtopology.Local,
	appFrontendAssetBaseUrl string,
	secretsDir string,
	keysDir string,
	otlpEndpoint string,
	stack *stackRun,
	appID string,
) []string {
	env := newAppEnv(current)
	env.addRunDefaults(kestrelURL, secretsDir, keysDir)
	env.addV8Defaults(secretsDir, stack)
	env.addPlatformDefaults(topology, appFrontendAssetBaseUrl, stack, platformAPIBase(topology, stack, appID))
	env.addOTLPDefaults(otlpEndpoint)
	env.addStackFakes(topology, stack)
	return env.entries()
}

// The settings that point an app's Nets Easy payments at the front door's fake (localtest/localtest/Nets/).
const (
	envNetsBaseURL      = "NetsPaymentSettings__BaseUrl"
	envNetsSecretAPIKey = "NetsPaymentSettings__SecretApiKey"
	// netsFakePath is the fake's prefix on the public origin. app-lib's client joins two of its three paths
	// absolutely ("/v1/payments"), which drops this path; the front door answers those at the root as well.
	netsFakePath = "/localtest/api/nets/"
	// netsPlaceholderKey is the secret key the fake accepts (any non-empty key); it replaces whatever key the app's
	// own settings carry, so a real key never leaves the machine.
	netsPlaceholderKey = "localtest-nets-fake-key"
)

// stackFakes is what a run against localtest-v2 gives every app so that its third-party integrations reach the
// stack's fakes instead of the real services: today Nets Easy, whose base URL and key some apps' own appsettings.json
// set to Nets' test or production API. An environment variable wins over every appsettings file, in v8 and v9 alike
// (v9's configurationOrder), so an app on the stack cannot reach the real Nets through its own settings; only an
// explicit value in the shell (or a v9 app's runtime-directory app-secrets file, which ranks above environment
// variables) still wins. Every app gets it, not only one with a payment task: the safety must not depend on finding
// the app's Nets settings, and for an app without payments the section only registers app-lib's Nets processor,
// which nothing selects (a processor is chosen by the id the app's order calculator names). nil against the localtest
// runtime, which has no fake.
func stackFakes(topology envtopology.Local, stack *stackRun) map[string]string {
	if stack == nil {
		return nil
	}
	return map[string]string{
		envNetsBaseURL:      topology.PublicBaseURL(envtopology.ComponentPlatform) + netsFakePath,
		envNetsSecretAPIKey: netsPlaceholderKey,
	}
}

// envAppFrontendAssetBaseURL is where the app's index page loads the app frontend from instead of its own
// /{org}/{app}/altinn-app-frontend/. App-lib 9 honours it only in Development (HomeController).
const envAppFrontendAssetBaseURL = "AppSettings__AppFrontendAssetBaseUrl"

// appFrontendOf is the AppSettings:AppFrontendAssetBaseUrl a run on a runtime version gets, "" for none; first wins:
// devFrontend (--dev-frontend, the frontend dev server), the shell's variable (kept by localPlatformValues), and against
// localtest-v2 the manifest's published app frontend for an app that serves none of its own. From v9 the frontend comes
// with the Altinn.App.Api package; an app that builds the library from source (setup.LibraryFromSource: the monorepo's
// test apps) has no /{org}/{app}/altinn-app-frontend/, so its page loads nothing, in the developer's browser and in
// pdf3, whose PDF of the page then never gets ready. Such an app gets the manifest's version on app-dist: an address on
// the internet that the browser and pdf3's Chromium reach alike, whatever the environment's name or ports. An app with
// the package keeps its bundled frontend. The runtime configuration ranks above the app's appsettings files, so a value
// there does not win over any of these.
func appFrontendOf(current []string, devFrontend string, setup LocalSetup, stack *stackRun) string {
	if devFrontend != "" {
		return devFrontend
	}
	if stack == nil || !setup.LibraryFromSource || newAppEnv(current).values[envAppFrontendAssetBaseURL] != "" {
		return ""
	}
	return stack.appFrontend
}

// addStackFakes sets stackFakes unless the shell has them.
func (e appEnv) addStackFakes(topology envtopology.Local, stack *stackRun) {
	for key, value := range stackFakes(topology, stack) {
		e.setDefault(key, value)
	}
}

// addV8Defaults sets what only app-lib 8 reads.
func (e appEnv) addV8Defaults(secretsDir string, stack *stackRun) {
	// v8 compatibility: app-lib 8 reads none of the three secrets variables addRunDefaults sets. It reads its
	// Maskinporten client from AppSettings:RuntimeSecretsDirectory (default /mnt/app-secrets, the platform's mount),
	// under the same file name. Pointing it at the same directory gives a v8 app the client a v9 app reads, the
	// developer's or, against localtest-v2, the local one.
	e.setDefault("AppSettings__RuntimeSecretsDirectory", secretsDir)
	// v8 compatibility: app-lib 8 reads that directory's app codes file only outside Development, so the payment
	// provider's callback code (the file's) is also given as ASPNETCORE_-prefixed variables, which rank below every
	// appsettings file: a code the app or the shell sets wins (appsecrets.V8PaymentsCallbackDefaults).
	for key, value := range appsecrets.V8PaymentsCallbackDefaults() {
		e.setDefault(key, value)
	}
	if stack == nil {
		return
	}
	// v8 compatibility: the certificate app-lib 8 signs its platform access tokens with (accessTokenSigning).
	e.setDefault("AccessTokenSettings__AccessTokenSigningCertificateFullPath", stack.signing.FullPath)
	e.setDefault("AccessTokenSettings__AccessTokenSigningKeysFolder", stack.signing.KeysFolder)
	e.setDefault("AccessTokenSettings__AccessTokenSigningCertificateFileName", stack.signing.FileName)
}

// localPlatformValues is the value of each key of runtime configuration that studioctl gives a local run, by the name
// of the environment variable that sets it in the setup v8 apps have, such as PlatformSettings__ApiStorageEndpoint.
// A variable from the shell wins, as it does for a v8 app. stack is set while localtest-v2 runs; the app's platform
// APIs are then its own route on the front door, through the platform proxy, as in a runtime cluster the proxy stands
// between the app and the platform.
func localPlatformValues(
	current []string,
	topology envtopology.Local,
	appFrontendAssetBaseUrl string,
	stack *stackRun,
	appID string,
) map[string]string {
	env := newAppEnv(current)
	env.addPlatformDefaults(topology, appFrontendAssetBaseUrl, stack, platformAPIBase(topology, stack, appID))
	return env.values
}

// platformProxyPath is the front door's route to the platform proxy, /platform-proxy/{org}/{app}/{api}/...: the
// front door sets the app's identity from the address, as Linkerd sets it from the connection in a runtime cluster.
const platformProxyPath = "/platform-proxy/"

// platformAPIBase is where an app calls the platform's APIs, v8 and v9 alike: through the platform proxy, at the app's
// own route, whenever it runs against localtest-v2 (the owner, 2026-12-25: the proxy is part of the stack, in full
// and minimal mode, with a proxy per service owner), and "" (the platform's public base) against the localtest
// runtime. A v8 app still signs its own token; the proxy replaces it. This is the one place that decides it.
func platformAPIBase(topology envtopology.Local, stack *stackRun, appID string) string {
	if stack == nil || appID == "" {
		return ""
	}
	return topology.PublicBaseURL(envtopology.ComponentPlatform) + platformProxyPath + appID
}

func newAppEnv(current []string) appEnv {
	values := make(map[string]string, len(current)+16)
	for _, entry := range current {
		key, value, ok := strings.Cut(entry, "=")
		if !ok || key == "" {
			continue
		}
		if _, exists := values[key]; !exists {
			values[key] = value
		}
	}
	return appEnv{values: values}
}

func (e appEnv) addRunDefaults(kestrelURL string, secretsDir string, keysDir string) {
	e.values[envAppRun] = "1"
	// Where the app's secrets are and what every file in that directory is called, named for the app exactly
	// as the platform names them for a deployed app - the same variables the operator's configuration map
	// sets in every environment (infra/runtime/apps-config/base/apps-runtime-common-env.yaml), because
	// studioctl is the platform for a local run. All three are set on every run: the app libraries require
	// them and fall back to nothing, and the directory is there by the time a spec is built, holding the
	// callback verification codes studioctl provisions for every local run. The Maskinporten client stored
	// with `studioctl app maskinporten set` lands under the name advertised here, and a client stored while
	// the app runs is picked up without a restart. None of the three is taken from the inherited
	// environment: the contract is studioctl's to state, not the shell's.
	e.values[appsecrets.EnvSecretsDir] = secretsDir
	e.values[appsecrets.EnvMaskinportenFileName] = appsecrets.MaskinportenFileName
	e.values[appsecrets.EnvAppCodesFileName] = appsecrets.AppCodesFileName
	// Where the app persists its data-protection keys, which is the one part a run can leave unsaid: a
	// native run keeps the app libraries' default, the developer's own home directory, and only a container
	// run is told a directory, the one studioctl mounts for it, as the platform tells a deployed app.
	if keysDir != "" {
		e.values[EnvKeysDirectory] = keysDir
	}
	e.setDefault("ASPNETCORE_ENVIRONMENT", "Development")
	e.setDefault(envKestrelURL, kestrelURL)
}

// addPlatformDefaults sets the platform values every setup gets. apiBase is where the app calls the platform's APIs,
// "" for the platform itself (platformAPIBase); the browser's pages (sign-in, logout) are always the platform's own.
func (e appEnv) addPlatformDefaults(
	topology envtopology.Local,
	appFrontendAssetBaseUrl string,
	stack *stackRun,
	apiBase string,
) {
	endpoints := newAppEndpointConfig(topology)
	api := endpoints.platform
	if apiBase != "" {
		api = apiBase
	}
	if appFrontendAssetBaseUrl != "" {
		e.values[envAppFrontendAssetBaseURL] = appFrontendAssetBaseUrl
	}
	e.setDefault("AppSettings__OpenIdWellKnownEndpoint", endpoints.platform+"/authentication/api/v1/openid/")
	e.setDefault("GeneralSettings__ExternalAppBaseUrl", topology.AppBaseURL())
	e.setDefault("GeneralSettings__HostName", topology.AppHostName())
	e.setDefault("PlatformSettings__ApiStorageEndpoint", api+"/storage/api/v1/")
	e.setDefault("PlatformSettings__ApiRegisterEndpoint", api+"/register/api/v1/")
	e.setDefault("PlatformSettings__ApiProfileEndpoint", api+"/profile/api/v1/")
	e.setDefault("PlatformSettings__ApiAuthenticationEndpoint", api+"/authentication/api/v1/")
	e.setDefault("PlatformSettings__ApiAuthorizationEndpoint", api+"/authorization/api/v1/")
	e.setDefault("PlatformSettings__ApiEventsEndpoint", api+"/events/api/v1/")
	e.setDefault("PlatformSettings__ApiPdf2Endpoint", endpoints.pdf)
	e.setDefault("PlatformSettings__ApiNotificationEndpoint", api+"/notifications/api/v1/")
	e.setDefault("PlatformSettings__ApiCorrespondenceEndpoint", api+"/correspondence/api/v1/")
	e.setDefault("PlatformSettings__ApiAccessManagementEndpoint", api+"/accessmanagement/api/v1/")
	e.setDefault("PlatformSettings__ApiWorkflowEngineEndpoint", endpoints.workflowEngine)
	if stack != nil {
		e.addArbeidsflateLinks(topology, stack.arbeidsflate)
		e.addAccessManagementLinks(topology, stack.accessManagement)
		// The app frontend's "Logg ut" goes to the platform's own logout, which signs the user out and lands on the
		// front door's Home (production Authentication, or minimal mode's emulation of it).
		e.setDefault("PlatformFrontendSettings__LogoutUrl", endpoints.platform+"/authentication/api/v1/logout")
	}
	// The app frontend takes every platform link from PlatformFrontendSettings and shows one that is not configured as
	// visibly broken, with an alert naming the missing setting. Localtest has no Arbeidsflate and no logout page of its
	// own, so the inbox and logout links go to localtest's start page - the fallback the frontend used to derive from
	// the page's host (http://<host>/). The dialog link falls back to the inbox link in the frontend; the profile and
	// parties links stay unset, so they show as not configured.
	localtestStartPage := topology.LocaltestURL() + "/"
	e.setDefault("PlatformFrontendSettings__ArbeidsflateInboxUrl", localtestStartPage)
	e.setDefault("PlatformFrontendSettings__LogoutUrl", localtestStartPage)
	// The values that are the same in every environment, as runtime version 9's common runtime configuration has
	// them (infra/runtime/apps-config/base/runtime-version-9-runtime-configuration.yaml). A v8 app has the same in its
	// appsettings.json.
	e.setDefault("PlatformSettings__Altinn3LibraryApiEndpoint", altinn3LibraryEndpoint)
	e.setDefault("AppSettings__RuntimeCookieName", "AltinnStudioRuntime")
	e.setDefault("GeneralSettings__AltinnPartyCookieName", "AltinnPartyId")
	e.setDefault("PlatformFrontendSettings__PostalCodesUrl", "https://altinncdn.no/postcodes/registry.json")
	e.setDefault("PlatformFrontendSettings__AltinnLogoUrl", "https://altinncdn.no/img/Altinn-logo-blue.svg")
	e.setDefault(
		"PlatformFrontendSettings__HelpCircleIllustrationUrl",
		"https://altinncdn.no/img/illustration-help-circle.svg",
	)
	// The page the app sends a user to when they must log in, with {goTo} for where to return. localtest serves
	// it at the same path as the platform.
	e.setDefault(
		"PlatformFrontendSettings__LoginUrl",
		endpoints.platform+"/authentication/api/v1/authentication?goto={goTo}",
	)
}

// addOTLPDefaults points the app at the environment's collector while one runs, and leaves the telemetry variables
// unset otherwise, so an app exports exactly when it has somewhere to export to. An endpoint from the shell wins,
// and an app with an endpoint, the collector's or the shell's, gets the other settings unless the shell sets them.
// An empty endpoint is no endpoint, as the SDK reads it.
func (e appEnv) addOTLPDefaults(otlpEndpoint string) {
	if e.values[envOTLPEndpoint] == "" && otlpEndpoint != "" {
		e.values[envOTLPEndpoint] = otlpEndpoint
	}
	if e.values[envOTLPEndpoint] != "" {
		// app-lib 8 sends OTLP over gRPC unless OTEL_EXPORTER_OTLP_PROTOCOL says otherwise (the SDK's default), as a v9
		// app does by its contract, so both reach the same receiver and no protocol is set here.
		e.setDefault(envMetricExportInterval, metricExportInterval)
		// v8 compatibility: app-lib 8 uses Application Insights unless UseOpenTelemetry is set, and prefers an
		// Application Insights connection string over OTLP unless UseOpenTelemetryCollector is; a v9 app reads neither.
		e.setDefault(envUseOpenTelemetry, "true")
		e.setDefault(envUseOpenTelemetryCollector, "true")
	}
}

// addArbeidsflateLinks sets the app frontend's Arbeidsflate links for localtest-v2. They are set before the
// localtest start page defaults, so those apply only to what this leaves unset. With the arbeidsflate group up,
// the inbox, dialog, profile and parties links go to the local Arbeidsflate. Without it, minimal mode included, only
// the inbox link is set, to the front door's Home, so "back to inbox" keeps a target. The frontend then falls back to
// the inbox link for the dialog link, and shows the profile and parties links as not configured.
// The party switch on the way to the inbox is addAccessManagementLinks'.
func (e appEnv) addArbeidsflateLinks(topology envtopology.Local, arbeidsflateUp bool) {
	if !arbeidsflateUp {
		e.setDefault(
			"PlatformFrontendSettings__ArbeidsflateInboxUrl",
			topology.PublicBaseURL(envtopology.ComponentPlatform)+"/",
		)
		return
	}
	arbeidsflate := topology.PublicBaseURL(envtopology.ComponentArbeidsflate)
	e.setDefault("PlatformFrontendSettings__ArbeidsflateInboxUrl", arbeidsflate+"/")
	e.setDefault("PlatformFrontendSettings__ArbeidsflateDialogUrl", arbeidsflate+"/inbox/{dialogId}")
	e.setDefault("PlatformFrontendSettings__ArbeidsflateProfileUrl", arbeidsflate+"/profile")
	e.setDefault("PlatformFrontendSettings__ArbeidsflatePartiesUrl", arbeidsflate+"/profile/parties")
}

// addAccessManagementLinks sets the app frontend's Access Management links for localtest-v2 while the access-management
// group runs: the party switch on the way to the inbox (the GUI's reportee/changeandredirect, which writes the party
// cookies and redirects to goTo) and the link to the GUI itself. Without the group both stay unset, as on a stack
// without the GUI: the inbox links go without a party switch and the access management link shows as not configured.
func (e appEnv) addAccessManagementLinks(topology envtopology.Local, accessManagementUp bool) {
	if !accessManagementUp {
		return
	}
	accessManagement := topology.PublicBaseURL(envtopology.ComponentAccessManagementUI) + "/accessmanagement"
	e.setDefault(
		"PlatformFrontendSettings__AccessManagementChangeAndRedirectUrl",
		accessManagement+"/api/v1/reportee/changeandredirect?partyId={partyId}&goTo={goTo}",
	)
	e.setDefault("PlatformFrontendSettings__AccessManagementUrl", accessManagement+"/ui")
}

func (e appEnv) setDefault(key, value string) {
	if _, exists := e.values[key]; exists {
		return
	}
	e.values[key] = value
}

func (e appEnv) entries() []string {
	keys := make([]string, 0, len(e.values))
	for key := range e.values {
		keys = append(keys, key)
	}
	sort.Strings(keys)

	entries := make([]string, 0, len(keys))
	for _, key := range keys {
		entries = append(entries, key+"="+e.values[key])
	}
	return entries
}
