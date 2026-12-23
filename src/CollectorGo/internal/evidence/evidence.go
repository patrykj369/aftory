// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// Package evidence finds out which executables and shared libraries a process runs (docs/90 §3). It follows the
// collector for C and C++ (src/CollectorNative, docs/88 §3), and both pass the same tests on real processes.
package evidence

import (
	"strings"
	"unicode"
	"unicode/utf8"
)

// Artifact is one file name of the release. Without a digest nobody can tell what runs.
type Artifact struct {
	Name            string
	Digest          string
	Loaded, Changed bool
}

// validName is what the contract accepts as the name of an artifact.
func validName(name string) bool {
	return name != "" && len(name) <= 260 && utf8.ValidString(name) && !strings.ContainsAny(name, `/\`) && !strings.ContainsFunc(name, unicode.IsControl)
}
