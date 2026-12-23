// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

//go:build linux

package evidence

import (
	"bytes"
	"cmp"
	"context"
	"crypto/sha256"
	"encoding/binary"
	"encoding/hex"
	"errors"
	"io"
	"io/fs"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"syscall"
)

const maxFiles = 200_000

// stamp is how a file looks without reading it. The change time also moves when a file with an old date is put in place.
type stamp struct {
	device, inode     uint64
	size              int64
	modified, changed int64
}

func stampOf(info fs.FileInfo) stamp {
	s := info.Sys().(*syscall.Stat_t)
	return stamp{uint64(s.Dev), s.Ino, s.Size, syscall.TimespecToNsec(s.Mtim), syscall.TimespecToNsec(s.Ctim)}
}

type file struct {
	path string
	seen stamp
	// Empty when it cannot be known what runs.
	digest          string
	loaded, changed bool
}

func (f *file) name() string { return filepath.Base(f.path) }

func (f *file) unknown() {
	f.digest = ""
	f.changed = true
}

type release struct {
	// Empty when the release is the running executable and nothing else.
	root   string
	files  []*file
	byPath map[string]*file
}

func (r *release) add(path string) *file {
	f := &file{path: path}
	r.files = append(r.files, f)
	r.byPath[path] = f
	return f
}

func open(path string) (*os.File, error) {
	return os.OpenFile(path, os.O_RDONLY|syscall.O_NONBLOCK|syscall.O_NOCTTY, 0)
}

// isNative tells an executable or a shared library by its header; not an object file or a core dump.
func isNative(path string) bool {
	f, err := open(path)
	if err != nil {
		return false
	}
	defer f.Close()
	header := make([]byte, 18)
	if _, err := f.ReadAt(header, 0); err != nil || !bytes.HasPrefix(header, []byte("\x7fELF")) {
		return false
	}
	kind := binary.LittleEndian.Uint16(header[16:])
	if header[5] == 2 {
		kind = binary.BigEndian.Uint16(header[16:])
	}
	return kind == 2 || kind == 3
}

type reader struct {
	ctx context.Context
	io.Reader
}

func (r reader) Read(p []byte) (int, error) {
	if err := r.ctx.Err(); err != nil {
		return 0, err
	}
	return r.Reader.Read(p)
}

// digestOf reads a file that must not change meanwhile; the digest is empty otherwise.
func digestOf(ctx context.Context, f *os.File) (stamp, string) {
	before, err := f.Stat()
	if err != nil {
		return stamp{}, ""
	}
	seen := stampOf(before)
	sum := sha256.New()
	// Without the wrapper around the hash, io.CopyBuffer would bring a buffer of its own.
	_, err = io.CopyBuffer(struct{ io.Writer }{sum}, reader{ctx, f}, make([]byte, 64*1024))
	after, statErr := f.Stat()
	if err != nil || statErr != nil || stampOf(after) != seen {
		return seen, ""
	}
	return seen, hex.EncodeToString(sum.Sum(nil))
}

// read is digestOf for a path. Not found and not readable are the same: nothing is known.
func read(ctx context.Context, path string) (stamp, string, bool) {
	f, err := open(path)
	if err != nil {
		return stamp{}, "", false
	}
	defer f.Close()
	seen, digest := digestOf(ctx, f)
	return seen, digest, true
}

func realPath(path string) (string, error) {
	real, err := filepath.EvalSymlinks(path)
	if err != nil {
		return "", err
	}
	return filepath.Abs(real)
}

// scan finds and reads every ELF executable and shared library under a directory, by its real path. Links to
// directories are not followed, links to files are.
func scan(ctx context.Context, directory string) (*release, error) {
	if directory == "" {
		return &release{byPath: map[string]*file{}}, nil
	}
	root, err := realPath(directory)
	if err != nil {
		return nil, errors.New("the application directory cannot be read")
	}
	r := &release{root: root, byPath: map[string]*file{}}
	visited := 0
	err = filepath.WalkDir(root, func(path string, entry fs.DirEntry, err error) error {
		if err != nil {
			if path == root {
				return errors.New("the application directory cannot be read")
			}
			// What nobody may read holds nothing this process could have loaded by itself.
			return nil
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		if visited++; visited > maxFiles {
			return errors.New("too many files; is it the right application directory?")
		}
		if entry.IsDir() {
			return nil
		}
		real := path
		if entry.Type()&fs.ModeSymlink != 0 {
			if real, err = realPath(path); err != nil {
				return nil
			}
		}
		if info, err := os.Stat(real); err != nil || !info.Mode().IsRegular() || !isNative(real) {
			return nil
		}
		// libshop.so, libshop.so.3 and libshop.so.3.0.1 are one file with links to it.
		if r.byPath[real] == nil {
			r.add(real)
		}
		return nil
	})
	if err != nil {
		return nil, err
	}
	for _, f := range r.files {
		f.seen, f.digest, _ = read(ctx, f.path)
	}
	return r, ctx.Err()
}

func (r *release) artifacts() []Artifact {
	all := make([]Artifact, 0, len(r.files))
	for _, f := range r.files {
		if validName(f.name()) {
			all = append(all, Artifact{f.name(), f.digest, f.loaded, f.changed})
		}
	}
	slices.SortStableFunc(all, func(a, b Artifact) int {
		return cmp.Or(strings.Compare(strings.ToLower(a.Name), strings.ToLower(b.Name)), strings.Compare(a.Name, b.Name))
	})
	// Aftory matches by name: the same name in several places is one artifact, and has no digest when they differ.
	kept := all[:0]
	for _, a := range all {
		if len(kept) == 0 || !strings.EqualFold(kept[len(kept)-1].Name, a.Name) {
			kept = append(kept, a)
			continue
		}
		known := &kept[len(kept)-1]
		if known.Digest != a.Digest {
			known.Digest = ""
		}
		known.Loaded = known.Loaded || a.Loaded
		known.Changed = known.Changed || a.Changed
	}
	return kept
}

// OfDirectory returns what a release consists of, for its manifest.
func OfDirectory(ctx context.Context, directory string) ([]Artifact, error) {
	r, err := scan(ctx, directory)
	if err != nil {
		return nil, err
	}
	for _, f := range r.files {
		if !validName(f.name()) {
			return nil, errors.New("a file has a name that Aftory does not accept")
		}
	}
	return r.artifacts(), nil
}
