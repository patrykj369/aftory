// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// Command conformance is the application that the conformance kit starts (contracts/collector): settings as arguments,
// then "status" and "stop" on standard input.
package main

import (
	"bufio"
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"strings"
	"time"

	collector "github.com/patrykj369/aftory/src/CollectorGo"
)

func word(text string) any {
	if text == "" {
		return nil
	}
	return text
}

func moment(t time.Time) any {
	if t.IsZero() {
		return nil
	}
	return t.UTC().Format("2006-01-02T15:04:05.000Z")
}

// build makes another executable of the same code: go build -ldflags=-X=main.build=other.
var build = "one"

func main() {
	var o collector.Options
	for _, argument := range os.Args[1:] {
		name, value, _ := strings.Cut(argument, "=")
		number, _ := strconv.Atoi(value)
		seconds := time.Duration(number) * time.Second
		switch name {
		case "enabled":
			o.Enabled = value == "true"
		case "endpoint":
			o.Endpoint = value
		case "installation":
			o.InstallationExternalID = value
		case "node":
			o.NodeExternalID = value
		case "claimed":
			o.ClaimedReleaseExternalID = value
		case "directory":
			o.ApplicationDirectory = value
		case "heartbeat":
			o.HeartbeatInterval = seconds
		case "queue":
			o.MaxQueuedEvents = number
		case "timeout":
			o.RequestTimeout = seconds
		case "retry":
			o.MaxRetryDelay = seconds
		default:
			os.Exit(2)
		}
	}
	c := collector.Start(o)
	fmt.Printf("{\"ready\":%t}\n", build != "")
	for lines := bufio.NewScanner(os.Stdin); lines.Scan() && lines.Text() != "stop"; {
		s := c.Status()
		text, _ := json.Marshal(map[string]any{"status": map[string]any{
			"enabled": s.Enabled, "disabledReason": word(s.DisabledReason), "lastObservedAt": moment(s.LastObservedAt), "lastDeliveredAt": moment(s.LastDeliveredAt),
			"lastFailure": word(s.LastFailure), "lastFailureAt": moment(s.LastFailureAt), "consecutiveFailures": s.ConsecutiveFailures, "queued": s.Queued, "dropped": s.Dropped,
		}})
		fmt.Println(string(text))
	}
}
