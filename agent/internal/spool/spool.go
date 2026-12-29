// Package spool is a durable on-disk queue for run reports that could not
// be delivered live. Files are written atomically (temp file, sync, rename)
// and replayed on a later invocation; the server's runId idempotency makes
// at-least-once replay safe. A queued file never contains the API key:
// replay reads it from the environment at drain time.
package spool

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io/fs"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strings"

	"github.com/kill74/nilo/agent/internal/report"
)

const (
	// maxDrainPerInvocation bounds how many queued reports one run replays.
	maxDrainPerInvocation = 100
	// maxFiles bounds inode usage during a long outage; new reports are
	// refused (with a warning from the caller) past this point.
	maxFiles = 10000
)

// ErrFull is returned by Enqueue when the spool already holds maxFiles reports.
var ErrFull = errors.New("spool is full")

// Enqueue atomically persists run as one spool file named by start time and
// runId, so directory order is chronological.
func Enqueue(dir string, run report.Run) error {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return fmt.Errorf("create spool dir: %w", err)
	}

	entries, err := os.ReadDir(dir)
	if err != nil {
		return fmt.Errorf("read spool dir: %w", err)
	}
	count := 0
	for _, e := range entries {
		if strings.HasSuffix(e.Name(), ".json") {
			count++
		}
	}
	if count >= maxFiles {
		return ErrFull
	}

	body, err := json.Marshal(run)
	if err != nil {
		return fmt.Errorf("marshal spooled run: %w", err)
	}

	tmp, err := os.CreateTemp(dir, ".tmp-*")
	if err != nil {
		return fmt.Errorf("create spool temp file: %w", err)
	}
	tmpName := tmp.Name()
	defer func() { _ = os.Remove(tmpName) }()

	if _, err := tmp.Write(body); err != nil {
		_ = tmp.Close()
		return fmt.Errorf("write spool file: %w", err)
	}
	if err := tmp.Sync(); err != nil {
		_ = tmp.Close()
		return fmt.Errorf("sync spool file: %w", err)
	}
	if err := tmp.Close(); err != nil {
		return fmt.Errorf("close spool file: %w", err)
	}

	name := fmt.Sprintf("%020d-%s.json", run.StartedAt.UnixNano(), run.RunID)
	if err := os.Rename(tmpName, filepath.Join(dir, name)); err != nil {
		return fmt.Errorf("rename spool file: %w", err)
	}
	syncDir(dir)
	return nil
}

// Drain replays queued reports oldest-first, at most maxDrainPerInvocation,
// removing each file only after a 2xx from the sender. Corrupt files and
// permanent 4xx failures (except 408/429) are renamed to <name>.dead and
// skipped so one poison file cannot block the queue. Transient failures
// (network, timeout, 401, 408, 429, 5xx) stop the drain with files kept.
func Drain(ctx context.Context, dir string, send func(context.Context, report.Run) error) error {
	entries, err := os.ReadDir(dir)
	if err != nil {
		if errors.Is(err, fs.ErrNotExist) {
			return nil
		}
		return fmt.Errorf("read spool dir: %w", err)
	}

	names := make([]string, 0, len(entries))
	for _, e := range entries {
		if !e.IsDir() && strings.HasSuffix(e.Name(), ".json") {
			names = append(names, e.Name())
		}
	}
	sort.Strings(names)

	for _, name := range names[:min(len(names), maxDrainPerInvocation)] {
		path := filepath.Join(dir, name)
		body, err := os.ReadFile(path)
		if err != nil {
			continue
		}
		var run report.Run
		if err := json.Unmarshal(body, &run); err != nil {
			deadLetter(path)
			continue
		}

		err = send(ctx, run)
		if err == nil {
			_ = os.Remove(path)
			continue
		}
		if isPermanentHTTPError(err) {
			deadLetter(path)
			continue
		}
		// Transient: keep this and all remaining files for a later run.
		return nil
	}
	return nil
}

func isPermanentHTTPError(err error) bool {
	var httpErr *report.HTTPError
	if !errors.As(err, &httpErr) {
		return false
	}
	code := httpErr.StatusCode
	return code >= 400 && code < 500 && code != http.StatusTooManyRequests && code != http.StatusRequestTimeout
}

func deadLetter(path string) {
	_ = os.Rename(path, path+".dead")
}

func syncDir(dir string) {
	f, err := os.Open(dir) //nolint:gosec // spool dir is operator-configured
	if err != nil {
		return
	}
	defer func() { _ = f.Close() }()
	_ = f.Sync() // best effort: unsupported on some platforms
}
