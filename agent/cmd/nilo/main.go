// Command nilo wraps a command and reports its result to the Nilo API.
//
// Usage: nilo run --task <name> -- <command> [args...]
//
// The wrapper never changes the wrapped command's outcome: it always exits
// with the command's exit code, even when reporting fails.
package main

import (
	"context"
	"fmt"
	"io"
	"net/http"
	"os"
	"strings"
	"time"

	"github.com/kill74/nilo/agent/internal/report"
	"github.com/kill74/nilo/agent/internal/runner"
	"github.com/kill74/nilo/agent/internal/spool"
)

// version is stamped at release time via -ldflags "-X main.version=<tag>".
var version = "dev"

const usage = `Usage: nilo run --task <name> -- <command> [args...]`

func main() {
	os.Exit(run(os.Args[1:], os.Stdin, os.Stdout, os.Stderr, os.Getenv))
}

func run(args []string, stdin io.Reader, stdout, stderr io.Writer, getenv func(string) string) int {
	if len(args) > 0 && args[0] == "version" {
		_, _ = fmt.Fprintf(stdout, "nilo %s\n", version)
		return 0
	}

	task, argv, err := parseArgs(args)
	if err != nil {
		warn(stderr, "nilo: %v\n", err)
		warn(stderr, "%s\n", usage)
		return 2
	}

	spoolDir := spoolDirFromEnv(getenv)
	drainSpool(spoolDir, getenv, stderr)

	result := runner.Run(argv, stdin, stdout, stderr)
	if result.StartError != nil {
		warn(stderr, "nilo: failed to start command %q: %v\n", argv[0], result.StartError)
	}
	reportResult(task, result, getenv, stderr, spoolDir)
	return result.ExitCode
}

// spoolDirFromEnv resolves the optional durable spool directory.
// NILO_SPOOL_DIR unset, empty, or "off" disables spooling.
func spoolDirFromEnv(getenv func(string) string) string {
	dir := strings.TrimSpace(getenv("NILO_SPOOL_DIR"))
	if dir == "" || strings.EqualFold(dir, "off") {
		return ""
	}
	return dir
}

// drainSpool replays queued reports before running the wrapped command, so
// server-side chronology is preserved. Best-effort: failures warn and the
// command still runs.
func drainSpool(dir string, getenv func(string) string, stderr io.Writer) {
	if dir == "" {
		return
	}
	baseURL := getenv("NILO_URL")
	apiKey := getenv("NILO_API_KEY")
	if baseURL == "" || apiKey == "" {
		return
	}
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	err := spool.Drain(ctx, dir, func(ctx context.Context, queued report.Run) error {
		return report.SendOnce(ctx, baseURL, apiKey, queued, http.DefaultClient)
	})
	if err != nil {
		warn(stderr, "nilo: failed to drain spool: %v\n", err)
	}
}

func parseArgs(args []string) (string, []string, error) {
	if len(args) == 0 || args[0] != "run" {
		return "", nil, fmt.Errorf("expected the run subcommand")
	}
	rest := args[1:]
	var task string
	i := 0
	for i < len(rest) {
		arg := rest[i]
		switch {
		case arg == "--":
			i++
			goto command
		case arg == "--task":
			if i+1 >= len(rest) {
				return "", nil, fmt.Errorf("--task requires a value")
			}
			task = rest[i+1]
			i += 2
		case strings.HasPrefix(arg, "--task="):
			task = strings.TrimPrefix(arg, "--task=")
			i++
		case strings.HasPrefix(arg, "-"):
			return "", nil, fmt.Errorf("unknown flag %q", arg)
		default:
			goto command
		}
	}
command:
	if task == "" {
		return "", nil, fmt.Errorf("--task is required")
	}
	if i >= len(rest) {
		return "", nil, fmt.Errorf("no command given")
	}
	return task, rest[i:], nil
}

// reportResult is best-effort by design: the golden rule is that reporting
// must never affect the wrapped command's exit code. When a spool directory
// is configured, undeliverable reports are queued there for replay instead
// of being dropped.
func reportResult(task string, result runner.Result, getenv func(string) string, stderr io.Writer, spoolDir string) {
	baseURL := getenv("NILO_URL")
	apiKey := getenv("NILO_API_KEY")

	payload := report.Run{
		RunID:      report.NewRunID(),
		Task:       task,
		StartedAt:  result.StartedAt,
		FinishedAt: result.FinishedAt,
		ExitCode:   result.ExitCode,
		Records:    result.Records,
	}

	if baseURL == "" || apiKey == "" {
		if spoolDir != "" {
			if err := spool.Enqueue(spoolDir, payload); err != nil {
				warn(stderr, "nilo: NILO_URL and NILO_API_KEY are not both set; run not reported and spool failed: %v\n", err)
			} else {
				warn(stderr, "nilo: NILO_URL and NILO_API_KEY are not both set; run queued in spool\n")
			}
			return
		}
		warn(stderr, "nilo: NILO_URL and NILO_API_KEY are not both set; run not reported\n")
		return
	}

	ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
	defer cancel()
	if err := report.Send(ctx, baseURL, apiKey, payload, http.DefaultClient); err != nil {
		if spoolDir != "" {
			if spoolErr := spool.Enqueue(spoolDir, payload); spoolErr != nil {
				warn(stderr, "nilo: failed to report run: %v; spool failed: %v\n", err, spoolErr)
			} else {
				warn(stderr, "nilo: failed to report run: %v (queued in spool)\n", err)
			}
			return
		}
		warn(stderr, "nilo: failed to report run: %v\n", err)
	}
}

// warn writes a diagnostic on a best-effort basis: a broken stderr must
// never change the wrapped command's exit code.
func warn(w io.Writer, format string, args ...any) {
	_, _ = fmt.Fprintf(w, format, args...)
}
