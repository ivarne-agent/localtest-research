package manifest

import (
	"fmt"
	"net/url"
	"regexp"
	"strings"
)

// AppFrontend is the published app frontend that the runners point an app at when the app serves none of its own: an
// app on a runtime version whose files reference no Altinn.App package, because it builds the library from source (the
// monorepo's test apps). From v9 the frontend comes bundled with the Altinn.App.Api package, so such an app has no
// /{org}/{app}/altinn-app-frontend/ and the browser and pdf3 load nothing. The runners give it
// AppSettings:AppFrontendAssetBaseUrl = AssetBaseURL(); an app with the package keeps its bundled frontend.
type AppFrontend struct {
	// Distribution is where the published app frontend versions are, without a trailing slash: Altinn Studio's
	// app-dist (https://altinn.studio/designer/app-dist), which serves every published version to any origin. It is on
	// the internet, the same address for the developer's browser and for pdf3's Chromium in its container.
	Distribution string `json:"distribution"`
	// Version is the published version the stack gives, such as 9.0.0-preview.20: a directory of Distribution
	// (app-dist's own rule for a version).
	Version string `json:"version"`
}

// AssetBaseURL is the base the app's index page loads altinn-app-frontend.js and .css from.
func (a AppFrontend) AssetBaseURL() string {
	return a.Distribution + "/" + a.Version
}

// appDistVersion is app-dist's rule for a version (Designer's AppDistController.VersionPattern), so the version names
// a directory and nothing else.
var appDistVersion = regexp.MustCompile(`^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}$`)

func (m *Manifest) checkAppFrontend() error {
	a := m.AppFrontend
	u, err := url.Parse(a.Distribution)
	if err != nil || (u.Scheme != "https" && u.Scheme != "http") || u.Host == "" || u.User != nil ||
		u.RawQuery != "" || u.Fragment != "" || strings.HasSuffix(a.Distribution, "/") {
		return fmt.Errorf(
			"%w: appFrontend.distribution %q is not an absolute http(s) URL without a trailing slash",
			errValue,
			a.Distribution,
		)
	}
	if !appDistVersion.MatchString(a.Version) {
		return fmt.Errorf("%w: appFrontend.version %q is not a version app-dist serves", errValue, a.Version)
	}
	return nil
}
