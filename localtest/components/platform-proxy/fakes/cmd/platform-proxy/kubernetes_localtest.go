//go:build localtest

// localtest: the proxy without Kubernetes. Patch 0001 moved upstream's in-cluster client into kubernetesClient, built
// without the localtest tag; this is the localtest build's kubernetesClient. It returns client-go's fake clientset (an
// in-memory object store with list and watch), filled with what the cluster would hold, so upstream's identity,
// subscriptionkey and signingsecret packages run their informers and reads against it unchanged:
//
//   - the accesstoken Secret in default, with accesstokencredentials.pfx read from the file apps mount, the stack's
//     shared test certificate (PLATFORM_PROXY_LOCAL_ACCESSTOKEN_FILE, default /accesstoken/accesstokencredentials.pfx),
//     read again when the file changes;
//   - for each app the front door has registered (GET PLATFORM_PROXY_LOCAL_APPS_URL, the front door's
//     localtest/api/apps, every second), the service account the app chart gives it in default, <org>-<app>-deployment
//     with the release <org>-<app> in Helm's annotation and the chart's label, and its subscription key Secret
//     <org>-<app> in the proxy's namespace (POD_NAMESPACE) with PLATFORM_PROXY_LOCAL_SUBSCRIPTION_KEY (default
//     localtest), which nothing in the stack checks. An app the front door no longer lists loses both.
//
// The front door sets l5d-client-id to that service account's Linkerd identity on the app's own route,
// /platform-proxy/<org>/<app>/ (localtest/Proxy/PlatformProxyRoute.cs), and removes any l5d- header the app sent.
package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"os"
	"sort"
	"strings"
	"time"

	corev1 "k8s.io/api/core/v1"
	apierrors "k8s.io/apimachinery/pkg/api/errors"
	metav1 "k8s.io/apimachinery/pkg/apis/meta/v1"
	"k8s.io/client-go/kubernetes"
	"k8s.io/client-go/kubernetes/fake"

	"altinn.studio/common/domain/app"
	"altinn.studio/platform-proxy/internal/identity"
	"altinn.studio/platform-proxy/internal/log"
	"altinn.studio/platform-proxy/internal/signingsecret"
	"altinn.studio/platform-proxy/internal/subscriptionkey"
)

const (
	localAccessTokenFileEnv     = "PLATFORM_PROXY_LOCAL_ACCESSTOKEN_FILE"
	localAppsURLEnv             = "PLATFORM_PROXY_LOCAL_APPS_URL"
	localSubscriptionKeyEnv     = "PLATFORM_PROXY_LOCAL_SUBSCRIPTION_KEY"
	defaultLocalAccessTokenFile = "/accesstoken/accesstokencredentials.pfx"
	defaultLocalSubscriptionKey = "localtest"
	// localChartName is the app chart's name, the suffix of the service account it gives each release.
	localChartName = "deployment"
	// maxServiceAccountName is where the chart cuts a resource's name, Kubernetes' limit for a label value.
	maxServiceAccountName = 63
	localSyncInterval     = time.Second
	localRequestTimeout   = 5 * time.Second
	// Helm's release annotation and the app chart's release label, which identity reads.
	releaseAnnotation = "meta.helm.sh/release-name"
	releaseLabel      = "release"
	// managedLabel marks the objects this file made, so a sync removes only those.
	managedLabel = "localtest.altinn.studio/platform-proxy"
)

var errLocalConfig = errors.New("the localtest platform proxy needs " + localAppsURLEnv +
	", the front door's app list, such as http://localtest:8080/localtest/api/apps")

// LocalServiceAccountName is the service account the app chart gives the app's release, <org>-<app>-deployment, cut at
// 63 characters. The front door names the same account in l5d-client-id.
func LocalServiceAccountName(release string) string {
	name := release + "-" + localChartName
	if len(name) > maxServiceAccountName {
		name = name[:maxServiceAccountName]
	}
	return name
}

func kubernetesClient() (kubernetes.Interface, error) {
	appsURL := os.Getenv(localAppsURLEnv)
	if appsURL == "" {
		return nil, errLocalConfig
	}
	namespace := os.Getenv(namespaceEnv)
	if namespace == "" {
		return nil, errInvalidNamespace
	}
	certificateFile := envOr(localAccessTokenFileEnv, defaultLocalAccessTokenFile)
	key, ok := subscriptionkey.Parse([]byte(envOr(localSubscriptionKeyEnv, defaultLocalSubscriptionKey)))
	if !ok {
		return nil, fmt.Errorf("%s is not a valid header value", localSubscriptionKeyEnv)
	}

	clientset := fake.NewClientset()
	source := &localCluster{
		logger:          log.NewComponent("localtest"),
		client:          clientset,
		http:            &http.Client{Timeout: localRequestTimeout},
		appsURL:         appsURL,
		namespace:       namespace,
		certificateFile: certificateFile,
		subscriptionKey: key,
	}
	// Once before the informers list, so the apps registered before the proxy started are there on its first list.
	source.sync(context.Background())
	go source.run(context.Background())
	return clientset, nil
}

func envOr(name, fallback string) string {
	if value := os.Getenv(name); value != "" {
		return value
	}
	return fallback
}

// localCluster keeps the fake clientset in step with the certificate file and the front door's apps.
type localCluster struct {
	logger          *slog.Logger
	client          kubernetes.Interface
	http            *http.Client
	appsURL         string
	namespace       string
	certificateFile string
	subscriptionKey string
	certificate     []byte
	apps            map[string]bool
	lastError       string
}

func (c *localCluster) run(ctx context.Context) {
	ticker := time.NewTicker(localSyncInterval)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			c.sync(ctx)
		}
	}
}

// sync brings the certificate and the apps up to date, and logs a failure once while it lasts.
func (c *localCluster) sync(ctx context.Context) {
	err := errors.Join(c.syncCertificate(ctx), c.syncApps(ctx))
	switch {
	case err == nil:
		c.lastError = ""
	case err.Error() != c.lastError:
		c.lastError = err.Error()
		c.logger.WarnContext(ctx, "Failed to read the local cluster's objects, keeping the last ones", "error", err)
	}
}

func (c *localCluster) syncCertificate(ctx context.Context) error {
	pfx, err := os.ReadFile(c.certificateFile)
	if err != nil {
		return fmt.Errorf("read the access token certificate: %w", err)
	}
	if bytes.Equal(pfx, c.certificate) {
		return nil
	}
	secret := &corev1.Secret{
		ObjectMeta: metav1.ObjectMeta{Name: signingsecret.Name, Namespace: signingsecret.Namespace},
		Data:       map[string][]byte{signingsecret.Key: pfx},
	}
	if err := c.apply(ctx, secret); err != nil {
		return err
	}
	c.certificate = pfx
	return nil
}

// frontDoorApp is an entry of the front door's GET localtest/api/apps.
type frontDoorApp struct {
	Org string `json:"org"`
	App string `json:"app"`
}

func (c *localCluster) syncApps(ctx context.Context) error {
	releases, err := c.registeredReleases(ctx)
	if err != nil {
		return err
	}
	var problems []error
	for _, release := range releases {
		if c.apps[release] {
			continue
		}
		if err := c.addApp(ctx, release); err != nil {
			problems = append(problems, err)
			continue
		}
		if c.apps == nil {
			c.apps = map[string]bool{}
		}
		c.apps[release] = true
		c.logger.InfoContext(ctx, "An app the front door registered can call the platform through the proxy",
			"release", release, "serviceAccount", LocalServiceAccountName(release))
	}
	current := map[string]bool{}
	for _, release := range releases {
		current[release] = true
	}
	for release := range c.apps {
		if current[release] {
			continue
		}
		if err := c.removeApp(ctx, release); err != nil {
			problems = append(problems, err)
			continue
		}
		delete(c.apps, release)
		c.logger.InfoContext(ctx, "An app the front door no longer lists is no longer identified", "release", release)
	}
	return errors.Join(problems...)
}

// registeredReleases are the Helm releases, <org>-<app>, of the apps the front door lists, sorted. An entry that is not
// an app's release by the platform's rule is left out: identity would never take it for an app.
func (c *localCluster) registeredReleases(ctx context.Context) ([]string, error) {
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, c.appsURL, http.NoBody)
	if err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	response, err := c.http.Do(request)
	if err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("list the front door's apps: %s answered %d", c.appsURL, response.StatusCode)
	}
	var listed []frontDoorApp
	if err := json.NewDecoder(response.Body).Decode(&listed); err != nil {
		return nil, fmt.Errorf("list the front door's apps: %w", err)
	}
	releases := make([]string, 0, len(listed))
	for _, entry := range listed {
		id, err := app.ParseRelease(strings.ToLower(entry.Org) + "-" + entry.App)
		if err != nil {
			continue
		}
		releases = append(releases, id.Release())
	}
	sort.Strings(releases)
	return releases, nil
}

func (c *localCluster) addApp(ctx context.Context, release string) error {
	account := &corev1.ServiceAccount{ObjectMeta: metav1.ObjectMeta{
		Name:        LocalServiceAccountName(release),
		Namespace:   identity.AppsNamespace,
		Annotations: map[string]string{releaseAnnotation: release},
		Labels:      map[string]string{releaseLabel: release, managedLabel: "true"},
	}}
	key := &corev1.Secret{
		ObjectMeta: metav1.ObjectMeta{
			Name:      release,
			Namespace: c.namespace,
			Labels:    map[string]string{managedLabel: "true"},
		},
		Data: map[string][]byte{subscriptionkey.DataKey: []byte(c.subscriptionKey)},
	}
	return errors.Join(c.apply(ctx, account), c.apply(ctx, key))
}

func (c *localCluster) removeApp(ctx context.Context, release string) error {
	accounts := c.client.CoreV1().ServiceAccounts(identity.AppsNamespace)
	secrets := c.client.CoreV1().Secrets(c.namespace)
	return errors.Join(
		ignoreNotFound(accounts.Delete(ctx, LocalServiceAccountName(release), metav1.DeleteOptions{})),
		ignoreNotFound(secrets.Delete(ctx, release, metav1.DeleteOptions{})),
	)
}

// apply creates the object, or replaces the one of that name.
func (c *localCluster) apply(ctx context.Context, object any) error {
	var err error
	switch o := object.(type) {
	case *corev1.Secret:
		secrets := c.client.CoreV1().Secrets(o.Namespace)
		if _, err = secrets.Create(ctx, o, metav1.CreateOptions{}); apierrors.IsAlreadyExists(err) {
			_, err = secrets.Update(ctx, o, metav1.UpdateOptions{})
		}
	case *corev1.ServiceAccount:
		accounts := c.client.CoreV1().ServiceAccounts(o.Namespace)
		if _, err = accounts.Create(ctx, o, metav1.CreateOptions{}); apierrors.IsAlreadyExists(err) {
			_, err = accounts.Update(ctx, o, metav1.UpdateOptions{})
		}
	default:
		return fmt.Errorf("unexpected object %T", object)
	}
	if err != nil {
		return fmt.Errorf("write %T: %w", object, err)
	}
	return nil
}

func ignoreNotFound(err error) error {
	if apierrors.IsNotFound(err) {
		return nil
	}
	return err
}
