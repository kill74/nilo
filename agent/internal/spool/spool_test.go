package spool

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"sync"
	"testing"
	"time"

	"github.com/kill74/nilo/agent/internal/report"
)

func sampleRun(id string, started time.Time) report.Run {
	records := int64(7)
	return report.Run{
		RunID:      id,
		Task:       "import-customers",
		StartedAt:  started,
		FinishedAt: started.Add(time.Minute),
		ExitCode:   3,
		Records:    &records,
	}
}

func spoolFiles(t *testing.T, dir string) []string {
	t.Helper()
	entries, err := os.ReadDir(dir)
	if err != nil {
		t.Fatalf("read spool dir: %v", err)
	}
	names := make([]string, 0, len(entries))
	for _, e := range entries {
		names = append(names, e.Name())
	}
	return names
}

func TestEnqueueWritesDecodeableFileWith0600AndNoTempLeft(t *testing.T) {
	dir := t.TempDir()
	run := sampleRun("4f0c2a9e-6b1d-4c57-9a3e-2d7f1b8c5e10", time.Date(2027, 1, 10, 2, 0, 0, 0, time.UTC))

	if err := Enqueue(dir, run); err != nil {
		t.Fatalf("Enqueue: %v", err)
	}

	names := spoolFiles(t, dir)
	if len(names) != 1 {
		t.Fatalf("spool files = %v, want exactly one", names)
	}
	path := filepath.Join(dir, names[0])
	info, err := os.Stat(path)
	if err != nil {
		t.Fatalf("stat spool file: %v", err)
	}
	if perm := info.Mode().Perm(); perm != 0o600 {
		t.Fatalf("spool file mode = %o, want 600", perm)
	}
	body, err := os.ReadFile(path)
	if err != nil {
		t.Fatalf("read spool file: %v", err)
	}
	var decoded report.Run
	if err := json.Unmarshal(body, &decoded); err != nil {
		t.Fatalf("decode spool file: %v", err)
	}
	if decoded.RunID != run.RunID || decoded.Task != run.Task || decoded.ExitCode != run.ExitCode ||
		decoded.Records == nil || *decoded.Records != 7 || !decoded.StartedAt.Equal(run.StartedAt) {
		t.Fatalf("decoded run = %+v, want %+v", decoded, run)
	}
}

func TestEnqueueConcurrentWritesAllFiles(t *testing.T) {
	dir := t.TempDir()
	const n = 20
	var wg sync.WaitGroup
	for i := range n {
		wg.Add(1)
		go func(i int) {
			defer wg.Done()
			run := sampleRun(fmt.Sprintf("00000000-0000-4000-8000-%012d", i), time.Unix(1_700_000_000+int64(i), 0).UTC())
			if err := Enqueue(dir, run); err != nil {
				t.Errorf("Enqueue %d: %v", i, err)
			}
		}(i)
	}
	wg.Wait()

	if got := len(spoolFiles(t, dir)); got != n {
		t.Fatalf("spool files = %d, want %d", got, n)
	}
}

// drainViaServer drains using single-attempt sends against a test server
// whose status depends on the runId in the body.
func drainViaServer(t *testing.T, dir string, statusFor func(runID string) int) {
	t.Helper()
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var run report.Run
		_ = json.NewDecoder(r.Body).Decode(&run)
		w.WriteHeader(statusFor(run.RunID))
	}))
	t.Cleanup(server.Close)

	err := Drain(context.Background(), dir, func(ctx context.Context, run report.Run) error {
		return report.SendOnce(ctx, server.URL, "k", run, server.Client())
	})
	if err != nil {
		t.Fatalf("Drain: %v", err)
	}
}

func TestDrainSuccessRemovesFileAndPreservesRunID(t *testing.T) {
	dir := t.TempDir()
	run := sampleRun("aaaaaaaa-0000-4000-8000-000000000001", time.Date(2027, 1, 10, 2, 0, 0, 0, time.UTC))
	if err := Enqueue(dir, run); err != nil {
		t.Fatalf("Enqueue: %v", err)
	}

	var gotIDs []string
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var got report.Run
		_ = json.NewDecoder(r.Body).Decode(&got)
		gotIDs = append(gotIDs, got.RunID)
		w.WriteHeader(http.StatusCreated)
	}))
	defer server.Close()

	err := Drain(context.Background(), dir, func(ctx context.Context, queued report.Run) error {
		return report.SendOnce(ctx, server.URL, "k", queued, server.Client())
	})
	if err != nil {
		t.Fatalf("Drain: %v", err)
	}
	if len(gotIDs) != 1 || gotIDs[0] != run.RunID {
		t.Fatalf("server received runIds %v, want [%s]", gotIDs, run.RunID)
	}
	if got := spoolFiles(t, dir); len(got) != 0 {
		t.Fatalf("spool files after drain = %v, want empty", got)
	}
}

func TestDrainTransient500StopsAndKeepsFiles(t *testing.T) {
	dir := t.TempDir()
	attempts := 0
	base := time.Date(2027, 1, 10, 2, 0, 0, 0, time.UTC)
	for i := range 2 {
		if err := Enqueue(dir, sampleRun(fmt.Sprintf("bbbbbbbb-0000-4000-8000-%012d", i), base.Add(time.Duration(i)*time.Minute))); err != nil {
			t.Fatalf("Enqueue: %v", err)
		}
	}

	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		attempts++
		w.WriteHeader(http.StatusInternalServerError)
	}))
	defer server.Close()

	err := Drain(context.Background(), dir, func(ctx context.Context, run report.Run) error {
		return report.SendOnce(ctx, server.URL, "k", run, server.Client())
	})
	if err != nil {
		t.Fatalf("Drain: %v", err)
	}
	if attempts != 1 {
		t.Fatalf("attempts = %d, want exactly 1 (stop on transient)", attempts)
	}
	if got := len(spoolFiles(t, dir)); got != 2 {
		t.Fatalf("spool files = %d, want 2 kept", got)
	}
}

func TestDrainPermanent400DeadLettersAndContinues(t *testing.T) {
	dir := t.TempDir()
	base := time.Date(2027, 1, 10, 2, 0, 0, 0, time.UTC)
	badID := "cccccccc-0000-4000-8000-000000000001"
	goodID := "cccccccc-0000-4000-8000-000000000002"
	if err := Enqueue(dir, sampleRun(badID, base)); err != nil {
		t.Fatalf("Enqueue bad: %v", err)
	}
	if err := Enqueue(dir, sampleRun(goodID, base.Add(time.Minute))); err != nil {
		t.Fatalf("Enqueue good: %v", err)
	}

	drainViaServer(t, dir, func(runID string) int {
		if runID == badID {
			return http.StatusBadRequest
		}
		return http.StatusCreated
	})

	names := spoolFiles(t, dir)
	if len(names) != 1 {
		t.Fatalf("spool files = %v, want one .dead file", names)
	}
	if got := names[0]; got[len(got)-5:] != ".dead" {
		t.Fatalf("remaining file = %q, want .dead suffix", got)
	}
}

func TestDrainCorruptFileDeadLettersAndContinues(t *testing.T) {
	dir := t.TempDir()
	if err := os.WriteFile(filepath.Join(dir, "00000000000000000000-corrupt.json"), []byte("{"), 0o600); err != nil {
		t.Fatalf("write corrupt file: %v", err)
	}
	if err := Enqueue(dir, sampleRun("dddddddd-0000-4000-8000-000000000001", time.Date(2027, 1, 10, 3, 0, 0, 0, time.UTC))); err != nil {
		t.Fatalf("Enqueue: %v", err)
	}

	drainViaServer(t, dir, func(string) int { return http.StatusCreated })

	names := spoolFiles(t, dir)
	if len(names) != 1 || names[0][len(names[0])-5:] != ".dead" {
		t.Fatalf("spool files = %v, want only the corrupt file dead-lettered", names)
	}
}

func TestDrainMissingDirIsNoop(t *testing.T) {
	err := Drain(context.Background(), filepath.Join(t.TempDir(), "does-not-exist"), func(context.Context, report.Run) error {
		return nil
	})
	if err != nil {
		t.Fatalf("Drain missing dir: %v", err)
	}
}
