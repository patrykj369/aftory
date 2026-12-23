// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build linux && cgo

// Command probe is a process that looks at itself when it is told to: probe <application directory>, then commands on
// standard input. It answers like the probe in src/CollectorNative/tests, so the same tests drive both.
package main

/*
#cgo LDFLAGS: -ldl
#include <dlfcn.h>
#include <stdlib.h>
static int load(const char *path) {
    void *library = dlopen(path, RTLD_NOW);
    int (*answer)(void) = library ? (int (*)(void))dlsym(library, "answer") : NULL;
    return answer ? answer() : -1;
}
*/
import "C"

import (
	"bufio"
	"context"
	"encoding/json"
	"fmt"
	"os"
	"strings"
	"time"
	"unsafe"

	"github.com/patrykj369/aftory/src/CollectorGo/internal/evidence"
)

func main() {
	var notes []string
	observer := evidence.NewObserver(os.Args[1], func(note string) { notes = append(notes, note) })
	var turn evidence.Turn
	lines := bufio.NewScanner(os.Stdin)
	for lines.Scan() {
		command, argument, _ := strings.Cut(lines.Text(), " ")
		var answer any = true
		switch command {
		case "look":
			found, err := observer.Look(context.Background())
			now := map[string]any{"problem": "", "notes": strings.Join(notes, " | ")}
			if err != nil {
				now["problem"] = err.Error()
			}
			for _, a := range found {
				now[a.Name] = map[string]any{"digest": a.Digest, "changed": a.Changed, "loaded": a.Loaded}
			}
			answer = now
		case "load":
			path := C.CString(argument)
			answer = int(C.load(path))
			C.free(unsafe.Pointer(path))
		case "compare":
			library, with, _ := strings.Cut(argument, " ")
			answer = evidence.SameCode(library, with)
		case "started":
			s := evidence.ReadStart()
			answer = map[string]any{"application": s.Application.UnixMilli(), "own": s.Own.UnixMilli(), "key": s.Key, "pid": os.Getpid(), "now": time.Now().UnixMilli()}
		case "take":
			answer = turn.Take(argument)
		case "give":
			turn.GiveUp()
		}
		text, _ := json.Marshal(answer)
		fmt.Println(string(text))
	}
}
