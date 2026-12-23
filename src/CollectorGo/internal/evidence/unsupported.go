// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build !linux

package evidence

import (
	"context"
	"errors"
	"time"
)

// Supported says whether this system lets a process find out what it runs.
const Supported = false

var errUnsupported = errors.New("the collector for Go runs on Linux only so far")

type Observer struct{}

func NewObserver(string, func(string)) *Observer { return &Observer{} }

func (*Observer) Look(context.Context) ([]Artifact, error) { return nil, errUnsupported }

func OfDirectory(context.Context, string) ([]Artifact, error) { return nil, errUnsupported }

type Start struct {
	Application, Own time.Time
	Key              string
}

func ReadStart() Start { return Start{} }

type Turn struct{}

func (*Turn) Take(string) bool { return true }
func (*Turn) GiveUp()          {}
