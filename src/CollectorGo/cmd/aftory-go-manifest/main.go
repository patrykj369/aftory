// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// Command aftory-go-manifest writes the manifest of a release (docs/90 §5) from the directory that ships. It chooses the
// files with the collector's code.
package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"regexp"
	"slices"
	"strings"
	"time"
	"unicode"
	"unicode/utf8"

	"github.com/patrykj369/aftory/src/CollectorGo/internal/evidence"
)

const usage = `aftory-go-manifest --release <id> --version <label> --application-directory <dir>
                   [--exclude <file name>]... [--published-at <RFC 3339 time>] [--out <file>]

Writes the manifest of a release: every executable and shared library in the directory that ships.
`

type names []string

func (n *names) String() string { return strings.Join(*n, ", ") }

func (n *names) Set(name string) error {
	*n = append(*n, name)
	return nil
}

type artifact struct {
	Name      string `json:"name"`
	Algorithm string `json:"algorithm"`
	Digest    string `json:"digest"`
}

type manifest struct {
	SchemaVersion int        `json:"schemaVersion"`
	Release       string     `json:"releaseExternalId"`
	Version       string     `json:"versionLabel"`
	Identity      string     `json:"identity"`
	PublishedAt   string     `json:"publishedAt,omitempty"`
	Artifacts     []artifact `json:"artifacts"`
}

func main() {
	os.Exit(run(os.Args[1:], os.Stdout, os.Stderr))
}

func run(args []string, stdout, stderr io.Writer) int {
	var excluded names
	m := manifest{SchemaVersion: 1, Identity: "sha256 of each executable and shared library"}
	flags := flag.NewFlagSet("aftory-go-manifest", flag.ContinueOnError)
	flags.SetOutput(stderr)
	flags.Usage = func() { fmt.Fprint(stderr, usage) }
	flags.StringVar(&m.Release, "release", "", "")
	flags.StringVar(&m.Version, "version", "", "")
	flags.StringVar(&m.PublishedAt, "published-at", "", "")
	directory := flags.String("application-directory", "", "")
	out := flags.String("out", "", "")
	flags.Var(&excluded, "exclude", "")
	if flags.Parse(args) != nil {
		return 2
	}
	wrong := ""
	if *directory == "" || flags.NArg() > 0 {
		wrong = "--application-directory is missing, or there is an argument too many."
	} else if !regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$`).MatchString(m.Release) || m.Version == "" ||
		utf8.RuneCountInString(m.Version) > 64 || strings.ContainsFunc(m.Version, unicode.IsControl) {
		wrong = "--release or --version is not valid."
	} else if _, err := time.Parse(time.RFC3339, m.PublishedAt); m.PublishedAt != "" && err != nil {
		wrong = "--published-at needs a time with an offset."
	}
	if wrong != "" {
		fmt.Fprintf(stderr, "%s\n\n%s", wrong, usage)
		return 2
	}
	if err := write(&m, *directory, excluded, *out, stdout); err != nil {
		fmt.Fprintln(stderr, err)
		return 1
	}
	return 0
}

func write(m *manifest, directory string, excluded names, out string, stdout io.Writer) error {
	found, err := evidence.OfDirectory(context.Background(), directory)
	if err != nil {
		return err
	}
	for _, a := range found {
		if slices.ContainsFunc(excluded, func(name string) bool { return strings.EqualFold(name, a.Name) }) {
			continue
		}
		if a.Digest == "" {
			return errors.New("It cannot be read, or two different files have this name: " + a.Name)
		}
		m.Artifacts = append(m.Artifacts, artifact{a.Name, "sha256", a.Digest})
	}
	if len(m.Artifacts) == 0 {
		return errors.New("No executable or shared library in the application directory.")
	}
	var text bytes.Buffer
	encoder := json.NewEncoder(&text)
	encoder.SetEscapeHTML(false)
	encoder.SetIndent("", "  ")
	if err := encoder.Encode(m); err != nil {
		return err
	}
	if out == "" {
		_, err = stdout.Write(text.Bytes())
		return err
	}
	if os.WriteFile(out, text.Bytes(), 0o644) != nil {
		return errors.New("The manifest cannot be written.")
	}
	fmt.Fprintf(stdout, "%d files -> %s\n", len(m.Artifacts), out)
	return nil
}
