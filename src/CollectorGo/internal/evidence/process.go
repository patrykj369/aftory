// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build linux

package evidence

import (
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

// Start is when the application started. Go programs do not fork, but a server may start itself again as its workers.
type Start struct {
	// Application is the start of the first process that runs this very executable and started the others.
	Application time.Time
	// Own is the start of this process.
	Own time.Time
	// Key is the same for all processes of one application start.
	Key string
}

type process struct {
	parent  int
	started uint64
}

func readProcess(pid int) (p process, ok bool) {
	text, err := os.ReadFile(fmt.Sprintf("/proc/%d/stat", pid))
	if err != nil {
		return p, false
	}
	// After the name in brackets: state, ppid, 17 more, starttime.
	fields := strings.Fields(string(text[strings.LastIndexByte(string(text), ')')+1:]))
	if len(fields) < 20 {
		return p, false
	}
	parent, err1 := strconv.Atoi(fields[1])
	started, err2 := strconv.ParseUint(fields[19], 10, 64)
	return process{parent, started}, err1 == nil && err2 == nil
}

// sinceBoot is the clock in which the kernel gives the start of a process. The standard library has no name for it.
func sinceBoot() time.Duration {
	const clockBoottime = 7
	var t syscall.Timespec
	if _, _, e := syscall.RawSyscall(syscall.SYS_CLOCK_GETTIME, clockBoottime, uintptr(unsafe.Pointer(&t)), 0); e != 0 {
		return 0
	}
	return time.Duration(t.Nano())
}

func bootTime() time.Time {
	for try := 0; ; try++ {
		now := time.Now()
		since := sinceBoot()
		// Again when this process had to wait between the two clocks.
		if try == 5 || time.Since(now) < time.Millisecond {
			return now.Add(-since)
		}
	}
}

// ReadStart follows the parents as long as they run the same file. A worker that reported its own start would look like a
// restart of everything, while older workers may still run the old code.
func ReadStart() Start {
	booted := bootTime()
	pid := os.Getpid()
	me, ok := readProcess(pid)
	mine, err := os.Stat("/proc/self/exe")
	if !ok || err != nil {
		now := time.Now()
		return Start{now, now, strconv.Itoa(pid)}
	}
	first := me
	for first.parent > 0 {
		theirs, err := os.Stat(fmt.Sprintf("/proc/%d/exe", first.parent))
		if err != nil || !os.SameFile(mine, theirs) {
			break
		}
		parent, ok := readProcess(first.parent)
		if !ok {
			break
		}
		pid, first = first.parent, parent
	}
	// The kernel counts in hundredths of a second here, whatever the machine.
	at := func(p process) time.Time { return booted.Add(time.Duration(p.started) * 10 * time.Millisecond) }
	return Start{at(first), at(me), fmt.Sprintf("%d/%d", pid, first.started)}
}

// Turn makes one process report for all that see the same code: those share a lock, and only the one that holds it
// reports. The system frees it when that process ends.
type Turn struct {
	lock *os.File
	key  string
}

// Take tells whether this process reports for everybody with this key. True too where no lock can be had: twice is harmless.
func (t *Turn) Take(key string) bool {
	if t.lock != nil && t.key == key {
		return true
	}
	t.GiveUp()
	folder := filepath.Join(os.TempDir(), fmt.Sprintf("aftory-collector-%d", os.Geteuid()))
	if err := os.Mkdir(folder, 0o700); err != nil && !os.IsExist(err) {
		return true
	}
	// In a directory everybody can write to, somebody else may have been first.
	found, err := os.Lstat(folder)
	if err != nil || !found.IsDir() || int(found.Sys().(*syscall.Stat_t).Uid) != os.Geteuid() || found.Mode().Perm()&0o022 != 0 {
		return true
	}
	lock, err := os.OpenFile(filepath.Join(folder, key[:32]+".lock"), os.O_RDWR|os.O_CREATE|syscall.O_NOFOLLOW, 0o600)
	if err != nil {
		return true
	}
	err = syscall.FcntlFlock(lock.Fd(), syscall.F_SETLK, &syscall.Flock_t{Type: syscall.F_WRLCK, Whence: io.SeekStart})
	if err != nil {
		lock.Close()
		return err != syscall.EACCES && err != syscall.EAGAIN
	}
	t.lock, t.key = lock, key
	return true
}

// GiveUp lets another process report. Whoever opened the file just before this gets a lock of its own: one event more,
// never a wrong one.
func (t *Turn) GiveUp() {
	if t.lock != nil {
		os.Remove(t.lock.Name())
		t.lock.Close()
		t.lock = nil
	}
}
