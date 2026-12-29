package main

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
)

func envOf(values map[string]string) func(string) string {
	return func(key string) string { return values[key] }
}

func TestRunPreservesExitCodeWhenAPIIsDown(t *testing.T) {
	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"run", "--task", "import-customers", "--", "sh", "-c", "exit 3"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(map[string]string{"NILO_URL": "http://127.0.0.1:1", "NILO_API_KEY": "top-secret-key"}),
	)
	if code != 3 {
		t.Fatalf("exit code = %d, want 3", code)
	}
	if strings.Contains(stderr.String(), "top-secret-key") {
		t.Fatalf("stderr leaks the API key: %s", stderr.String())
	}
}

func TestRunReportsNonexistentCommandAs127(t *testing.T) {
	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"run", "--task=import-customers", "--", "/definitely/not/a/command"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(map[string]string{"NILO_URL": "http://127.0.0.1:1", "NILO_API_KEY": "k"}),
	)
	if code != 127 {
		t.Fatalf("exit code = %d, want 127", code)
	}
}

func TestRunWithoutAPIConfigStillRunsCommand(t *testing.T) {
	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"run", "--task", "import-customers", "--", "sh", "-c", "echo ran; exit 5"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(map[string]string{}),
	)
	if code != 5 {
		t.Fatalf("exit code = %d, want 5", code)
	}
	if !strings.Contains(stdout.String(), "ran") {
		t.Fatalf("command output was not forwarded: %q", stdout.String())
	}
}

func TestRunRequiresTaskFlag(t *testing.T) {
	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"run", "--", "echo", "hi"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(map[string]string{}),
	)
	if code != 2 {
		t.Fatalf("exit code = %d, want 2", code)
	}
}

func TestVersionSubcommandPrintsVersion(t *testing.T) {
	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"version"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(map[string]string{}),
	)
	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if !strings.Contains(stdout.String(), "nilo") {
		t.Fatalf("version output = %q, want it to name the program", stdout.String())
	}
}

func TestRunSpoolsWhenAPIDownAndReplaysOnNextRun(t *testing.T) {
	var mu sync.Mutex
	status := http.StatusInternalServerError
	var received []string
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		var body map[string]any
		_ = json.NewDecoder(r.Body).Decode(&body)
		mu.Lock()
		received = append(received, body["runId"].(string))
		current := status
		mu.Unlock()
		w.WriteHeader(current)
	}))
	defer server.Close()

	spoolDir := t.TempDir()
	env := map[string]string{
		"NILO_URL":       server.URL,
		"NILO_API_KEY":   "k",
		"NILO_SPOOL_DIR": spoolDir,
	}

	var stdout, stderr bytes.Buffer
	code := run(
		[]string{"run", "--task", "import-customers", "--", "sh", "-c", "exit 3"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(env),
	)
	if code != 3 {
		t.Fatalf("first exit code = %d, want 3 (command code preserved)", code)
	}
	entries, err := os.ReadDir(spoolDir)
	if err != nil {
		t.Fatalf("read spool dir: %v", err)
	}
	jsonFiles := 0
	for _, e := range entries {
		if strings.HasSuffix(e.Name(), ".json") {
			jsonFiles++
		}
	}
	if jsonFiles != 1 {
		t.Fatalf("spool .json files = %d, want 1 queued report", jsonFiles)
	}

	mu.Lock()
	status = http.StatusCreated
	mu.Unlock()
	stderr.Reset()
	code = run(
		[]string{"run", "--task", "import-customers", "--", "sh", "-c", "exit 7"},
		strings.NewReader(""),
		&stdout,
		&stderr,
		envOf(env),
	)
	if code != 7 {
		t.Fatalf("second exit code = %d, want 7", code)
	}

	entries, err = os.ReadDir(spoolDir)
	if err != nil {
		t.Fatalf("read spool dir after replay: %v", err)
	}
	for _, e := range entries {
		if strings.HasSuffix(e.Name(), ".json") {
			t.Fatalf("spool file %s remains after successful replay", filepath.Join(spoolDir, e.Name()))
		}
	}

	mu.Lock()
	defer mu.Unlock()
	if len(received) < 2 {
		t.Fatalf("server received %d reports, want at least the replay + live run", len(received))
	}
	// First live attempt(s) failed with 500 under the first runId; the replay
	// must deliver that same runId before the second run's report.
	firstID := received[0]
	replayAt := -1
	for i, id := range received {
		if id == firstID && i > 0 {
			replayAt = i
			break
		}
	}
	if replayAt < 0 {
		t.Fatalf("spooled runId %s was never replayed; received %v", firstID, received)
	}
}
