// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

// The Go lab application (PSCP-110): a web server in one file, with a library and the collector in it.
package main

import (
	"fmt"
	"log"
	"net/http"
	"os"
	"runtime/debug"
	"strconv"
	"time"

	collector "github.com/patrykj369/aftory/src/CollectorGo"
	"golang.org/x/text/language"
)

// Set by lab/lab.sh: go build -ldflags=-X=main.label=...
var label, variant string

func library() string {
	build, _ := debug.ReadBuildInfo()
	for _, module := range build.Deps {
		if module.Path == "golang.org/x/text" {
			return module.Version
		}
	}
	return "unknown"
}

func main() {
	// For the step in which the file is replaced before the collector looks.
	late, _ := strconv.Atoi(os.Getenv("LAB_LATE"))
	time.Sleep(time.Duration(late) * time.Millisecond)
	collector.Start(collector.Options{
		Enabled:                true,
		Endpoint:               os.Getenv("LAB_AFTORY"),
		InstallationExternalID: os.Getenv("LAB_INSTALLATION_ID"),
		NodeExternalID:         os.Getenv("LAB_NODE_ID"),
		HeartbeatInterval:      10 * time.Second,
	})
	http.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		tags, _, _ := language.ParseAcceptLanguage(r.Header.Get("Accept-Language"))
		fmt.Fprintf(w, "Lab app %s %s, library %s, process %d, %d languages\n", label, variant, library(), os.Getpid(), len(tags))
	})
	log.Fatal(http.ListenAndServe("127.0.0.1:"+os.Getenv("LAB_PORT"), nil))
}
