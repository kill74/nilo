package runner

import (
	"bytes"
	"strings"
	"testing"
)

func TestRunPreservesExitCode(t *testing.T) {
	var stdout, stderr bytes.Buffer
	result := Run([]string{"sh", "-c", "exit 7"}, strings.NewReader(""), &stdout, &stderr)
	if result.ExitCode != 7 {
		t.Fatalf("exit code = %d, want 7", result.ExitCode)
	}
	if result.StartError != nil {
		t.Fatalf("unexpected start error: %v", result.StartError)
	}
}

func TestRunReadsLastRecordsMarker(t *testing.T) {
	var stdout, stderr bytes.Buffer
	script := "echo hello; echo NILO_RECORDS=10; echo middle; echo NILO_RECORDS=25"
	result := Run([]string{"sh", "-c", script}, strings.NewReader(""), &stdout, &stderr)
	if result.ExitCode != 0 {
		t.Fatalf("exit code = %d, want 0 (stderr: %s)", result.ExitCode, stderr.String())
	}
	if result.Records == nil || *result.Records != 25 {
		t.Fatalf("records = %v, want 25", result.Records)
	}
	if !strings.Contains(stdout.String(), "NILO_RECORDS=25") {
		t.Fatalf("stdout was not forwarded, got %q", stdout.String())
	}
}

func TestRunWithoutMarkerLeavesRecordsNil(t *testing.T) {
	var stdout, stderr bytes.Buffer
	result := Run([]string{"sh", "-c", "echo done"}, strings.NewReader(""), &stdout, &stderr)
	if result.Records != nil {
		t.Fatalf("records = %v, want nil", *result.Records)
	}
}

func TestRunToleratesVeryLongLines(t *testing.T) {
	var stdout, stderr bytes.Buffer
	script := "head -c 200000 /dev/zero | tr '\\0' 'a'; echo; echo NILO_RECORDS=3"
	result := Run([]string{"sh", "-c", script}, strings.NewReader(""), &stdout, &stderr)
	if result.ExitCode != 0 {
		t.Fatalf("exit code = %d, want 0", result.ExitCode)
	}
	if result.Records == nil || *result.Records != 3 {
		t.Fatalf("records = %v, want 3", result.Records)
	}
	if !strings.HasSuffix(stdout.String(), "NILO_RECORDS=3\n") {
		t.Fatalf("forwarded output does not end with the marker line")
	}
}

func TestRunNonexistentCommandReturns127(t *testing.T) {
	var stdout, stderr bytes.Buffer
	result := Run([]string{"/definitely/not/a/nilo-test-command"}, strings.NewReader(""), &stdout, &stderr)
	if result.ExitCode != 127 {
		t.Fatalf("exit code = %d, want 127", result.ExitCode)
	}
	if result.StartError == nil {
		t.Fatalf("expected a start error, got nil")
	}
}

func TestRunKilledBySignalReturns128PlusSignal(t *testing.T) {
	var stdout, stderr bytes.Buffer
	result := Run([]string{"sh", "-c", "kill -TERM $$"}, strings.NewReader(""), &stdout, &stderr)
	if result.ExitCode != 143 {
		t.Fatalf("exit code = %d, want 143 (128 + SIGTERM)", result.ExitCode)
	}
}

func TestParseRecordsLine(t *testing.T) {
	cases := []struct {
		line string
		want int64
		ok   bool
	}{
		{"NILO_RECORDS=0", 0, true},
		{"NILO_RECORDS=250", 250, true},
		{"  NILO_RECORDS=7  ", 7, true},
		{"NILO_RECORDS=", 0, false},
		{"NILO_RECORDS=-1", 0, false},
		{"NILO_RECORDS=abc", 0, false},
		{"prefix NILO_RECORDS=5", 0, false},
		{"NILO_RECORDSX=5", 0, false},
	}
	for _, tc := range cases {
		got, ok := ParseRecordsLine(tc.line)
		if ok != tc.ok || (ok && got != tc.want) {
			t.Errorf("ParseRecordsLine(%q) = %d, %v; want %d, %v", tc.line, got, ok, tc.want, tc.ok)
		}
	}
}
