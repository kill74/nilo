package main

import (
	"bytes"
	"strings"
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
