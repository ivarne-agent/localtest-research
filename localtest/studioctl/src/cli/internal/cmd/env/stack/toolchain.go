package stack

import (
	"context"
	"fmt"
	"os"
	"runtime"

	"altinn.studio/devenv/pkg/container/types"
	"altinn.studio/studioctl/internal/osutil"
)

// RuntimeClient is what RuntimeUser asks of a container client.
type RuntimeClient interface {
	Toolchain() types.ContainerToolchain
	Details(ctx context.Context) types.RuntimeDetails
}

// RuntimeUser decides how a container that reads or writes the developer's files runs on the client's
// runtime: as the developer's uid:gid (empty on Windows, which has no uids and where Docker Desktop's file
// sharing makes mounts readable anyway), with podman keeping that uid inside the container, and with bind
// mounts relabelled where SELinux enforces. Every runtime's containers and an app container run the same way.
// Only on podman does it ask the runtime whether SELinux is enabled.
func RuntimeUser(ctx context.Context, client RuntimeClient) (user, usernsMode string, relabelBinds bool) {
	if runtime.GOOS != osutil.OSWindows {
		user = fmt.Sprintf("%d:%d", os.Getuid(), os.Getgid())
	}
	if client.Toolchain().Platform == types.PlatformPodman {
		usernsMode = "keep-id"
		relabelBinds = client.Details(ctx).SELinux
	}
	return user, usernsMode, relabelBinds
}
