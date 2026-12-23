// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// Package collector is the Aftory Collector SDK for Go (PSCP-110, docs/90).
//
//	collector.Start(collector.Options{
//		Enabled:                true,
//		Endpoint:               "https://aftory.customer.example",
//		InstallationExternalID: "hospital-north-prod",
//	})
//
// It observes its own process at start-up and on a heartbeat and pushes each observation to the operator's Aftory. It
// opens no port, works in one goroutine of its own, and nothing it does can block or fail the application.
package collector

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"log"
	"math/rand/v2"
	"os"
	"runtime"
	"sync"
	"time"

	"github.com/patrykj369/aftory/src/CollectorGo/internal/evidence"
)

const (
	// Method is what an administrator of Aftory has to allow in the evidence policy. The evidence is the same as in the
	// collector for C and C++.
	Method       = "collector-sdk-native-v1"
	version      = "0.1"
	maxEvent     = 1 << 20
	maxArtifacts = 5000
)

// Status is what the collector did last, for the application's own health page. A zero time means never.
type Status struct {
	Enabled             bool
	DisabledReason      string
	LastObservedAt      time.Time
	LastDeliveredAt     time.Time
	LastFailure         string
	LastFailureAt       time.Time
	ConsecutiveFailures int
	Queued              int
	Dropped             int
	// Standby: another process of this application runs the same code and reports it.
	Standby bool
}

// Collector of this process.
type Collector struct {
	settings settings
	observer *evidence.Observer
	started  evidence.Start
	turn     evidence.Turn
	stop     context.CancelFunc
	done     chan struct{}

	mutex  sync.Mutex
	status Status
	queue  [][]byte
}

var (
	starting sync.Mutex
	current  *Collector
)

// Start starts the collector of this process. It never fails: Status says why a collector is off. While one runs, another
// call returns that one.
func Start(options Options) *Collector {
	starting.Lock()
	defer starting.Unlock()
	if current != nil {
		return current
	}
	c := &Collector{done: make(chan struct{})}
	c.settings.Log = options.Log
	if reason := c.settings.read(options); reason != "" {
		c.status.DisabledReason = reason
		level := Warning
		// Not asking for it, or asking it not to run, is no problem to report.
		if reason == "not_enabled" || reason == "opted_out" {
			level = Info
		}
		c.stop = func() {}
		close(c.done)
		c.say(level, "off ("+reason+")")
		return c
	}
	c.status.Enabled = true
	c.started = evidence.ReadStart()
	c.observer = evidence.NewObserver(c.settings.ApplicationDirectory, func(note string) { c.say(Warning, note) })
	var ctx context.Context
	ctx, c.stop = context.WithCancel(context.Background())
	current = c
	go c.run(ctx)
	return c
}

// Status of this moment.
func (c *Collector) Status() Status {
	c.mutex.Lock()
	defer c.mutex.Unlock()
	s := c.status
	s.Queued = len(c.queue)
	return s
}

// Stop ends the reports of this process. Not needed at exit.
func (c *Collector) Stop() {
	c.stop()
	<-c.done
	c.mutex.Lock()
	if c.status.Enabled {
		c.status.Enabled, c.status.DisabledReason, c.queue = false, "not_enabled", nil
	}
	c.mutex.Unlock()
	starting.Lock()
	if current == c {
		current = nil
	}
	starting.Unlock()
}

func (c *Collector) say(level Level, message string) {
	if c.settings.Log != nil {
		c.settings.Log(level, message)
	} else if level == Warning {
		log.Print("Aftory collector: " + message)
	}
}

func (c *Collector) failed(code string, level Level, message string) {
	c.mutex.Lock()
	c.status.LastFailure, c.status.LastFailureAt = code, time.Now()
	c.status.ConsecutiveFailures++
	c.mutex.Unlock()
	c.say(level, message+" ["+code+"]")
}

func (c *Collector) run(ctx context.Context) {
	defer close(c.done)
	defer c.turn.GiveUp()
	defer func() {
		// A mistake in the collector, or in the application's log function, must not end the application.
		if recover() != nil {
			c.mutex.Lock()
			c.status.Enabled, c.status.DisabledReason = false, "internal_error"
			c.mutex.Unlock()
		}
	}()
	s := &c.settings
	c.say(Info, fmt.Sprintf("reports node %s of installation %s to %s every %s", s.NodeExternalID, s.InstallationExternalID, s.origin, s.HeartbeatInterval))
	var next time.Time
	for ctx.Err() == nil {
		if !time.Now().Before(next) {
			next = time.Now().Add(s.HeartbeatInterval)
			c.observe(ctx)
		}
		wait := time.Until(next)
		if retry, again := c.deliver(ctx); again {
			wait = min(wait, retry)
		}
		timer := time.NewTimer(wait)
		select {
		case <-ctx.Done():
		case <-timer.C:
		}
		timer.Stop()
	}
}

type artifact struct {
	Name      string  `json:"name"`
	Algorithm string  `json:"algorithm"`
	Digest    *string `json:"digest"`
	Changed   bool    `json:"diskChangedSinceStartup"`
	Loaded    bool    `json:"loaded"`
}

type event struct {
	SchemaVersion    int        `json:"schemaVersion"`
	EventID          string     `json:"eventId"`
	Kind             string     `json:"kind"`
	Installation     string     `json:"installationExternalId"`
	Node             string     `json:"nodeExternalId"`
	ObservedAt       string     `json:"observedAt"`
	ProcessStartedAt string     `json:"processStartedAt"`
	Method           string     `json:"method"`
	Runtime          string     `json:"runtime"`
	ClaimedRelease   string     `json:"claimedReleaseExternalId,omitempty"`
	Artifacts        []artifact `json:"artifacts"`
}

func sum(text string) string {
	digest := sha256.Sum256([]byte(text))
	return hex.EncodeToString(digest[:])
}

func moment(t time.Time) string { return t.UTC().Format("2006-01-02T15:04:05.000Z") }

// observe looks at the process once and queues the event, unless there is nothing to send or another process sends it.
func (c *Collector) observe(ctx context.Context) {
	found, err := c.observer.Look(ctx)
	if ctx.Err() != nil {
		return
	}
	if err != nil {
		// No event: Aftory keeps what it knew and freshness shows the gap.
		c.failed("not_observed", Warning, "the process could not be observed: "+err.Error())
		return
	}
	s, now := &c.settings, time.Now()
	// The same for processes that would say the same. Which files are loaded differs between them and does not count.
	view := fmt.Sprintln(s.url, s.InstallationExternalID, s.NodeExternalID, s.ClaimedReleaseExternalID, s.ApplicationDirectory, c.started.Key)
	artifacts := make([]artifact, len(found))
	for i, a := range found {
		artifacts[i] = artifact{Name: a.Name, Algorithm: "sha256", Changed: a.Changed, Loaded: a.Loaded}
		if a.Digest != "" {
			artifacts[i].Digest = &found[i].Digest
		}
		view += fmt.Sprintln(a.Name, a.Digest, a.Changed)
	}
	mine := c.turn.Take(sum(view))
	c.mutex.Lock()
	c.status.LastObservedAt, c.status.Standby = now, !mine
	c.mutex.Unlock()
	if !mine {
		return
	}
	started := c.started.Application
	if started.After(now) {
		// The clock may have been set back since the start.
		started = now
	}
	id := fmt.Sprintf("go-%s-%d-%d-%d", s.NodeExternalID, started.UnixMilli(), now.UnixMilli(), os.Getpid())
	if len(id) > 128 {
		id = "go-" + sum(id)[:40]
	}
	body, err := json.Marshal(event{1, id, "runtime", s.InstallationExternalID, s.NodeExternalID, moment(now), moment(started), Method,
		fmt.Sprintf("%s %s/%s", runtime.Version(), runtime.GOOS, runtime.GOARCH), s.ClaimedReleaseExternalID, artifacts})
	if err != nil || len(body) > maxEvent || len(artifacts) > maxArtifacts {
		c.failed("too_large", Warning, "the observation is larger than the event limit and was not sent")
		return
	}
	c.mutex.Lock()
	defer c.mutex.Unlock()
	if len(c.queue) == s.MaxQueuedEvents {
		c.queue = c.queue[1:]
		c.status.Dropped++
	}
	c.queue = append(c.queue, body)
}

// backoff is 2 s, 4 s, 8 s ... up to the maximum, give or take 20%.
func (c *Collector) backoff() time.Duration {
	delay := min(time.Second<<min(c.Status().ConsecutiveFailures, 20), c.settings.MaxRetryDelay)
	return time.Duration(float64(delay) * (0.8 + 0.4*rand.Float64()))
}

// deliver sends what is queued, oldest first. It returns how long to wait before trying again, when there is a need to.
func (c *Collector) deliver(ctx context.Context) (retry time.Duration, again bool) {
	for ctx.Err() == nil {
		c.mutex.Lock()
		if len(c.queue) == 0 {
			c.mutex.Unlock()
			return 0, false
		}
		body := c.queue[0]
		c.mutex.Unlock()

		answer, problem, timeout := c.post(ctx, body)
		delivered := false
		switch {
		case ctx.Err() != nil:
			return 0, false
		case timeout:
			c.failed("timeout", Info, "Aftory did not answer in time")
			return c.backoff(), true
		case problem != "":
			c.failed("unreachable", Info, "Aftory could not be reached: "+problem)
			return c.backoff(), true
		case answer.status == 200 || answer.status == 201 || answer.status == 202:
			delivered = true
			c.mutex.Lock()
			c.status.LastDeliveredAt, c.status.LastFailure, c.status.ConsecutiveFailures = time.Now(), "", 0
			c.mutex.Unlock()
			// Accepted, but it does not count: the log says why, so that the vendor can fix the identity.
			if reasons, quarantined := answer.quarantined(); quarantined {
				c.say(Warning, "Aftory quarantined the observation of node "+c.settings.NodeExternalID+": "+reasons)
			}
		case answer.status == 429:
			c.failed("rate_limited", Info, "Aftory asked to slow down")
			if answer.retryAfter >= 0 {
				return min(answer.retryAfter, c.settings.MaxRetryDelay), true
			}
			return c.backoff(), true
		case answer.status >= 500:
			c.failed("server_error", Info, fmt.Sprintf("Aftory answered %d", answer.status))
			return c.backoff(), true
		default:
			code := map[int]string{401: "unauthorized", 403: "forbidden"}[answer.status]
			if code == "" {
				code = "rejected"
			}
			c.failed(code, Warning, fmt.Sprintf("Aftory refused the observation (%d); it is not sent again", answer.status))
		}
		c.mutex.Lock()
		c.queue = c.queue[1:]
		if !delivered {
			c.status.Dropped++
		}
		c.mutex.Unlock()
	}
	return 0, false
}
