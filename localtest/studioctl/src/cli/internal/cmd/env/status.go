package env

// ContainerImage is the image a container was created from: its build, and the reference it
// came from when that reference still resolves to the same build.
type ContainerImage struct {
	Ref     string
	ImageID string
}

// ContainerStatus describes one environment container.
type ContainerStatus struct {
	Name string `json:"name"`
	// Image is the reference the container came from, empty when studioctl cannot name it:
	// an image built from the local checkout, or a component the running environment
	// configured differently from this command.
	Image string `json:"image,omitempty"`
	// ImageID identifies the build the container was created from, which a moving tag does
	// not. Empty when there is no container to read it from.
	ImageID string `json:"imageId,omitempty"`
	Status  string `json:"status"`
}

// Status is the runtime status payload of `env status`.
type Status struct {
	// URL is where the environment serves the platform, set while it answers there.
	URL string `json:"url,omitempty"`
	// Mode is the localtest-v2 mode when it is not the default stack: "minimal".
	Mode string `json:"mode,omitempty"`
	// ServiceOwner is the service owner localtest-v2 serves (env up --service-owner): only its apps run on the stack.
	ServiceOwner string `json:"serviceOwner,omitempty"`
	// Emulated are the containers the front door emulates in that mode, in start order.
	Emulated []string `json:"emulated,omitempty"`
	// OTLPEndpoint is the OTLP/gRPC receiver an app on the host sends its telemetry to, on the free loopback port the
	// environment chose (localtest-v2 while it runs a receiver), for another program to point at too. Empty for none.
	OTLPEndpoint string            `json:"otlpEndpoint,omitempty"`
	Containers   []ContainerStatus `json:"containers"`
	Running      bool              `json:"running"`
	AnyRunning   bool              `json:"anyRunning"`
}
