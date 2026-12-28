// Package runner executes the wrapped command and captures its outcome.
package runner

import (
	"io"
	"os"
	"os/exec"
	"os/signal"
	"strconv"
	"strings"
	"sync/atomic"
	"syscall"
	"time"
)

// maxLineBytes caps how much of one stdout line is retained while scanning
// for the records marker, so a command emitting a never-ending line cannot
// grow memory without bound. The marker itself is a short line.
const maxLineBytes = 64 * 1024

// Result describes one finished (or failed-to-start) command execution.
type Result struct {
	ExitCode   int
	Records    *int64
	StartedAt  time.Time
	FinishedAt time.Time
	StartError error
}

// Run executes argv directly (no shell), forwarding stdin, stdout and stderr
// to the given streams while watching stdout for the last NILO_RECORDS=<n>
// line. Output is streamed, never buffered in full.
func Run(argv []string, stdin io.Reader, stdout, stderr io.Writer) Result {
	started := time.Now().UTC()
	result := Result{StartedAt: started}

	cmd := exec.Command(argv[0], argv[1:]...)
	cmd.Stdin = stdin
	cmd.Stderr = stderr

	stdoutPipe, err := cmd.StdoutPipe()
	if err != nil {
		result.ExitCode = 127
		result.StartError = err
		result.FinishedAt = time.Now().UTC()
		return result
	}

	var process atomic.Pointer[os.Process]
	stopSignals := forwardSignals(&process)
	defer stopSignals()

	tracker := &recordsTracker{}
	copyDone := make(chan struct{})
	go func() {
		copyTracked(stdout, stdoutPipe, tracker)
		close(copyDone)
	}()

	if err := cmd.Start(); err != nil {
		<-copyDone
		result.ExitCode = 127
		result.StartError = err
		result.FinishedAt = time.Now().UTC()
		return result
	}
	process.Store(cmd.Process)

	<-copyDone
	waitErr := cmd.Wait()
	result.FinishedAt = time.Now().UTC()
	result.Records = tracker.Value()
	result.ExitCode = exitCodeOf(cmd, waitErr)
	return result
}

func forwardSignals(process *atomic.Pointer[os.Process]) func() {
	signals := make(chan os.Signal, 2)
	signal.Notify(signals, os.Interrupt, syscall.SIGTERM)
	go func() {
		for sig := range signals {
			if proc := process.Load(); proc != nil {
				_ = proc.Signal(sig)
			}
		}
	}()
	return func() {
		signal.Stop(signals)
		close(signals)
	}
}

func exitCodeOf(cmd *exec.Cmd, waitErr error) int {
	if waitErr == nil {
		return 0
	}
	if cmd.ProcessState != nil {
		if code := cmd.ProcessState.ExitCode(); code >= 0 {
			return code
		}
		// Killed by a signal: follow the shell convention of 128 + signal.
		if status, ok := cmd.ProcessState.Sys().(syscall.WaitStatus); ok && status.Signaled() {
			return 128 + int(status.Signal())
		}
	}
	return 1
}

// copyTracked streams src to dst in chunks while feeding every byte through
// the records tracker. Only the current line (capped) is retained.
func copyTracked(dst io.Writer, src io.Reader, tracker *recordsTracker) {
	buf := make([]byte, 8192)
	for {
		n, err := src.Read(buf)
		if n > 0 {
			chunk := buf[:n]
			tracker.Feed(chunk)
			_, _ = dst.Write(chunk)
		}
		if err != nil {
			return
		}
	}
}

type recordsTracker struct {
	line    []byte
	records *int64
}

func (t *recordsTracker) Feed(chunk []byte) {
	for _, b := range chunk {
		if b == '\n' {
			t.flushLine()
			continue
		}
		t.line = append(t.line, b)
		if len(t.line) > maxLineBytes {
			// Keep the tail: a marker at the end of an oversized line is
			// still found, and memory stays bounded either way.
			t.line = append([]byte(nil), t.line[len(t.line)-maxLineBytes:]...)
		}
	}
}

func (t *recordsTracker) flushLine() {
	if value, ok := ParseRecordsLine(string(t.line)); ok {
		copied := value
		t.records = &copied
	}
	t.line = t.line[:0]
}

func (t *recordsTracker) Value() *int64 {
	// A final line without a trailing newline still counts.
	t.flushLine()
	return t.records
}

// ParseRecordsLine reports whether line is exactly NILO_RECORDS=<n>.
func ParseRecordsLine(line string) (int64, bool) {
	trimmed := strings.TrimSpace(line)
	const prefix = "NILO_RECORDS="
	if !strings.HasPrefix(trimmed, prefix) {
		return 0, false
	}
	digits := trimmed[len(prefix):]
	if digits == "" {
		return 0, false
	}
	for _, r := range digits {
		if r < '0' || r > '9' {
			return 0, false
		}
	}
	value, err := strconv.ParseInt(digits, 10, 64)
	if err != nil {
		return 0, false
	}
	return value, true
}
