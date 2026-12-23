// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build linux

package evidence

import (
	"bufio"
	"bytes"
	"context"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"syscall"
	"time"
)

// Supported says whether this system lets a process find out what it runs.
const Supported = true

// Files written later than this after the start may not be what the process loaded. File systems round their times.
const slack = time.Second

const deletedMark = " (deleted)"

// Observer looks at its own process. The kernel says which files are mapped as code, by device and inode, so a file that
// was replaced is not taken for the one that runs. The executable is read through /proc/self/exe, which stays the running
// one whatever happens to its name.
type Observer struct {
	// Directory is the one that ships. Empty when that is the executable and nothing else.
	Directory string
	// Note is told what the vendor has to know, without the paths of directories.
	Note func(string)

	started  time.Time
	lastLook time.Time
	release  *release
}

func NewObserver(directory string, note func(string)) *Observer {
	return &Observer{Directory: directory, Note: note, started: ReadStart().Own}
}

// Look returns the artifacts of the release as this process runs them.
func (o *Observer) Look(ctx context.Context) ([]Artifact, error) {
	now := time.Now()
	r, first := o.release, o.release == nil
	if first {
		var err error
		if r, err = scan(ctx, o.Directory); err != nil {
			return nil, err
		}
		for _, f := range r.files {
			if !validName(f.name()) {
				o.Note("a file has a name that Aftory does not accept, and is not reported")
			}
		}
	} else {
		moved := false
		if r.root != "" {
			// The directory now is another one: a link to the current release was switched.
			root, err := realPath(o.Directory)
			moved = err != nil || root != r.root
		}
		for _, f := range r.files {
			f.changed = f.changed || moved || f.differs(ctx)
		}
	}
	executable, err := lookAtExecutable(ctx, r, first)
	if err == nil {
		err = o.lookAtLibraries(ctx, r, executable, first)
	}
	if err == nil {
		err = ctx.Err()
	}
	if err != nil {
		return nil, err
	}
	o.release, o.lastLook = r, now
	for _, f := range r.files {
		if f.loaded {
			return r.artifacts(), nil
		}
	}
	return r.artifacts(), errors.New("nothing under the application directory is loaded; check that setting")
}

// differs tells whether another content is there now. Touched, or copied over with the same bytes, is no change.
func (f *file) differs(ctx context.Context) bool {
	info, err := os.Stat(f.path)
	if err != nil {
		return true
	}
	if stampOf(info) == f.seen {
		return false
	}
	now, digest, _ := read(ctx, f.path)
	if ctx.Err() != nil {
		return false
	}
	if digest == "" || digest != f.digest {
		return true
	}
	f.seen = now
	return false
}

func (r *release) holds(path string) bool {
	return r.root == "/" || r.root != "" && strings.HasPrefix(path, r.root+"/")
}

func lookAtExecutable(ctx context.Context, r *release, first bool) (string, error) {
	unreadable := errors.New("the running executable cannot be read")
	path, err := os.Readlink("/proc/self/exe")
	if err != nil {
		return "", unreadable
	}
	if _, err := os.Lstat(path); err != nil {
		path = strings.TrimSuffix(path, deletedMark)
	}
	if !first {
		return path, nil
	}
	f := r.byPath[path]
	if f == nil && r.root != "" && !r.holds(path) {
		return path, nil
	}
	// Through its handle, so the digest is right even after the file was replaced.
	seen, digest, ok := read(ctx, "/proc/self/exe")
	if !ok {
		return "", unreadable
	}
	if f == nil {
		f = r.add(path)
		if info, err := os.Stat(path); err == nil && stampOf(info) == seen {
			f.seen, f.digest = seen, digest
		}
	}
	f.loaded = true
	if digest == "" || digest != f.digest {
		f.seen, f.digest, f.changed = seen, digest, true
	}
	return path, nil
}

func (f *file) writtenAfter(t time.Time) bool {
	limit := t.Add(slack).UnixNano()
	return f.seen.modified > limit || f.seen.changed > limit
}

func (o *Observer) lookAtLibraries(ctx context.Context, r *release, executable string, first bool) error {
	mapped, err := mappings()
	if err != nil {
		return errors.New("the list of loaded files cannot be read")
	}
	since := o.lastLook
	if first {
		since = o.started
		// What is there but not loaded rests on the dates of the files.
		for _, f := range r.files {
			if f.path != executable && f.writtenAfter(o.started) {
				f.unknown()
			}
		}
	}
	for _, m := range mapped {
		f := r.byPath[m.path]
		switch {
		case f != nil && m.path == executable:
		case f != nil:
			// Loaded since the last look: replaced before that, or rewritten in place, it is not the file that was read.
			if !f.loaded && f.digest != "" && (f.changed || !m.is(f)) {
				f.unknown()
			}
			f.loaded = true
		case r.holds(m.path):
			// Came after the first look, or was gone before it.
			f = r.add(m.path)
			f.loaded = true
			known := false
			if !m.deleted {
				f.seen, f.digest, known = read(ctx, f.path)
			}
			if !known || !m.is(f) || f.writtenAfter(since) {
				f.unknown()
			}
		default:
			// What belongs to the system is no news, unless the release brings something of that name.
			for _, own := range r.files {
				if strings.EqualFold(own.name(), filepath.Base(m.path)) && own.digest != "" {
					own.digest = ""
					o.Note(own.name() + " is loaded from another directory than the application directory")
				}
			}
		}
	}
	return nil
}

// mapping is one file mapped as code.
type mapping struct {
	path               string
	deleted            bool
	device, inode      uint64
	start, end, offset uint64
}

func mappings() ([]mapping, error) {
	list, err := os.Open("/proc/self/maps")
	if err != nil {
		return nil, err
	}
	defer list.Close()
	var all []mapping
	known := map[mapping]bool{}
	lines := bufio.NewScanner(list)
	lines.Buffer(nil, 64*1024)
	for lines.Scan() {
		m, ok := parseMapping(lines.Text())
		key := mapping{path: m.path, deleted: m.deleted, device: m.device, inode: m.inode}
		if ok && !known[key] {
			known[key] = true
			all = append(all, m)
		}
	}
	return all, lines.Err()
}

// parseMapping reads "start-end rights offset major:minor inode   path"; the path may contain spaces.
func parseMapping(line string) (m mapping, ok bool) {
	var rights string
	var major, minor uint64
	if n, _ := fmt.Sscanf(line, "%x-%x %s %x %x:%x %d", &m.start, &m.end, &rights, &m.offset, &major, &minor, &m.inode); n < 7 || len(rights) < 3 || rights[2] != 'x' {
		return m, false
	}
	at := strings.IndexByte(line, '/')
	if at < 0 {
		return m, false
	}
	m.path, m.deleted = strings.CutSuffix(line[at:], deletedMark)
	m.device = minor&0xff | (major&0xfff)<<8 | (minor&^0xff)<<12 | (major&^0xfff)<<32
	return m, true
}

// is tells whether the file as it was read is the one that is mapped.
func (m mapping) is(f *file) bool {
	if m.deleted {
		return false
	}
	if m.device == f.seen.device && m.inode == f.seen.inode {
		return true
	}
	// btrfs, and overlayfs on older kernels, give other numbers here than stat() does.
	info, err := os.Stat(f.path)
	return err == nil && stampOf(info) == f.seen && m.sameCode(f.path)
}

// sameCode compares the code mapped here with the code in a file, byte by byte. The kernel copies the memory: another
// thread may unload this library at any moment, and that must not be a crash.
func (m mapping) sameCode(path string) bool {
	disk, err := open(path)
	if err != nil {
		return false
	}
	defer disk.Close()
	memory, err := os.OpenFile("/proc/self/mem", os.O_RDONLY|syscall.O_CLOEXEC, 0)
	if err != nil {
		return false
	}
	defer memory.Close()
	compared := false
	for at := m.start; at < m.end; {
		expected := make([]byte, min(m.end-at, 64*1024))
		n, _ := disk.ReadAt(expected, int64(m.offset+at-m.start))
		if n == 0 {
			// The last page goes on after the end of the file.
			break
		}
		found := make([]byte, n)
		if _, err := memory.ReadAt(found, int64(at)); err != nil || !bytes.Equal(found, expected[:n]) {
			return false
		}
		compared = true
		at += uint64(n)
	}
	return compared
}

// SameCode compares the code of a loaded library with a file. For the tests.
func SameCode(library, path string) bool {
	all, _ := mappings()
	for _, m := range all {
		if strings.Contains(m.path, library) {
			return m.sameCode(path)
		}
	}
	return false
}
