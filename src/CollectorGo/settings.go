// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

package collector

import (
	"net"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"

	"github.com/patrykj369/aftory/src/CollectorGo/internal/evidence"
)

// Options of the collector. A text or a number that is left out means the default.
type Options struct {
	// Enabled: nothing is sent without it. AFTORY_COLLECTOR_DISABLED=true on the machine wins over it.
	Enabled bool
	// Endpoint is the address of the customer's Aftory: https, or http to this machine. The token comes from the
	// environment variable AFTORY_COLLECTOR_TOKEN only.
	Endpoint string
	// InstallationExternalID is required.
	InstallationExternalID string
	// NodeExternalID is the name of the machine in lower case by default.
	NodeExternalID string
	// ClaimedReleaseExternalID is only a claim; Aftory never recognises a release by it.
	ClaimedReleaseExternalID string
	// ApplicationDirectory is the directory that ships, when there is more in it than the executable: shared libraries,
	// plug-ins or other programs. By default the release is the running executable alone.
	ApplicationDirectory string
	// HeartbeatInterval is the time between observations, 10 s to 24 h. Default 15 min.
	HeartbeatInterval time.Duration
	// MaxQueuedEvents is 10 by default.
	MaxQueuedEvents int
	// RequestTimeout is 10 s by default.
	RequestTimeout time.Duration
	// MaxRetryDelay is 5 min by default.
	MaxRetryDelay time.Duration
	// Log gets the messages, which hold neither the token nor the path of a directory. By default warnings go to log.Print.
	Log func(level Level, message string)
}

// Level of a log message.
type Level int

const (
	Info Level = iota
	Warning
)

func (l Level) String() string {
	if l == Info {
		return "info"
	}
	return "warning"
}

var externalID = regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$`)

type settings struct {
	Options
	url, origin string
	// A function, because fmt prints every text of a structure, also of one that an application only has a pointer to.
	token func() string
}

func hasSpaceOrControl(text string) bool {
	return strings.ContainsFunc(text, func(r rune) bool { return r < 0x21 || r > 0x7e })
}

// endpoint accepts https, or http to this machine; no credentials, query or fragment.
func (s *settings) endpoint(address string) bool {
	u, err := url.Parse(address)
	if err != nil || hasSpaceOrControl(address) || strings.ContainsAny(address, `\?#@`) || u.Hostname() == "" || u.Opaque != "" {
		return false
	}
	if u.Scheme != "https" {
		ip := net.ParseIP(u.Hostname())
		if u.Scheme != "http" || !(strings.EqualFold(u.Hostname(), "localhost") || ip != nil && ip.IsLoopback()) {
			return false
		}
	}
	s.origin = u.Scheme + "://" + u.Host
	s.url = strings.TrimRight(address, "/") + "/api/v1/ingest/events"
	return true
}

// read returns why the collector stays off, or nothing. Opt-out comes first, then opt-in, then what a request needs.
func (s *settings) read(o Options) string {
	switch strings.ToLower(strings.TrimSpace(os.Getenv("AFTORY_COLLECTOR_DISABLED"))) {
	case "1", "true", "yes":
		return "opted_out"
	}
	if !o.Enabled {
		return "not_enabled"
	}
	if !evidence.Supported {
		return "platform_unsupported"
	}
	if !s.endpoint(strings.TrimSpace(o.Endpoint)) {
		return "endpoint_invalid"
	}
	token := strings.TrimSpace(os.Getenv("AFTORY_COLLECTOR_TOKEN"))
	if token == "" || hasSpaceOrControl(token) {
		return "token_missing"
	}
	s.token = func() string { return token }
	for _, id := range []*string{&o.InstallationExternalID, &o.NodeExternalID, &o.ClaimedReleaseExternalID} {
		*id = strings.TrimSpace(*id)
	}
	if o.NodeExternalID == "" {
		host, _ := os.Hostname()
		o.NodeExternalID = strings.ToLower(host)
	}
	if !externalID.MatchString(o.InstallationExternalID) || !externalID.MatchString(o.NodeExternalID) ||
		o.ClaimedReleaseExternalID != "" && !externalID.MatchString(o.ClaimedReleaseExternalID) {
		return "identity_invalid"
	}
	if o.HeartbeatInterval == 0 {
		o.HeartbeatInterval = 15 * time.Minute
	}
	if o.HeartbeatInterval < 10*time.Second || o.HeartbeatInterval > 24*time.Hour {
		return "heartbeat_invalid"
	}
	if o.MaxQueuedEvents == 0 {
		o.MaxQueuedEvents = 10
	}
	if o.RequestTimeout == 0 {
		o.RequestTimeout = 10 * time.Second
	}
	if o.MaxRetryDelay == 0 {
		o.MaxRetryDelay = 5 * time.Minute
	}
	if o.MaxQueuedEvents < 1 || o.MaxQueuedEvents > 1000 || o.RequestTimeout < time.Millisecond || o.RequestTimeout > time.Hour ||
		o.MaxRetryDelay < 2*time.Second || o.MaxRetryDelay > 24*time.Hour {
		return "setting_invalid"
	}
	if o.ApplicationDirectory != "" {
		// A relative path would mean another directory once the application changes its own.
		directory, err := filepath.Abs(o.ApplicationDirectory)
		if found, statErr := os.Stat(directory); err != nil || statErr != nil || !found.IsDir() {
			return "setting_invalid"
		}
		o.ApplicationDirectory = directory
	}
	s.Options = o
	return ""
}
