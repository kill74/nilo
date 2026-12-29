// Package report sends run results to the Nilo API.
package report

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"
)

// Run is the JSON payload accepted by POST /api/v1/runs.
type Run struct {
	RunID      string    `json:"runId"`
	Task       string    `json:"task"`
	StartedAt  time.Time `json:"startedAt"`
	FinishedAt time.Time `json:"finishedAt"`
	ExitCode   int       `json:"exitCode"`
	Records    *int64    `json:"records,omitempty"`
}

const maxAttempts = 3
const attemptTimeout = 5 * time.Second

// Overridable in tests to keep retry cases fast.
var retryBaseDelay = 250 * time.Millisecond

// HTTPError reports a non-2xx response from the API. Callers (the spool
// drain) use StatusCode to distinguish permanent 4xx failures from
// transient ones worth retrying later.
type HTTPError struct {
	StatusCode int
}

func (e *HTTPError) Error() string {
	return fmt.Sprintf("report request failed with status %d", e.StatusCode)
}

// requestError marks failures that retrying cannot fix (marshal/build).
type requestError struct{ err error }

func (e *requestError) Error() string { return e.err.Error() }
func (e *requestError) Unwrap() error { return e.err }

// NewRunID returns a random UUID (version 4) identifying one run.
func NewRunID() string {
	var b [16]byte
	if _, err := rand.Read(b[:]); err != nil {
		// crypto/rand failure is effectively impossible on supported
		// platforms; fall back to a timestamp-derived value rather
		// than failing the wrapped command.
		return fmt.Sprintf("00000000-0000-4000-8000-%012d", time.Now().UnixNano()%1_000_000_000_000)
	}
	b[6] = (b[6] & 0x0f) | 0x40
	b[8] = (b[8] & 0x3f) | 0x80
	return fmt.Sprintf("%x-%x-%x-%x-%x", b[0:4], b[4:6], b[6:8], b[8:10], b[10:16])
}

// SendOnce makes a single POST attempt. A non-2xx response yields an
// *HTTPError; the API key is only ever placed in the Authorization header.
func SendOnce(ctx context.Context, baseURL, apiKey string, run Run, client *http.Client) error {
	if client == nil {
		client = http.DefaultClient
	}
	body, err := json.Marshal(run)
	if err != nil {
		return &requestError{fmt.Errorf("marshal run: %w", err)}
	}
	url := strings.TrimRight(baseURL, "/") + "/api/v1/runs"

	attemptCtx, cancelAttempt := context.WithTimeout(ctx, attemptTimeout)
	defer cancelAttempt()
	req, err := http.NewRequestWithContext(attemptCtx, http.MethodPost, url, bytes.NewReader(body))
	if err != nil {
		return &requestError{fmt.Errorf("build report request: %w", err)}
	}
	req.Header.Set("Authorization", "Bearer "+apiKey)
	req.Header.Set("Content-Type", "application/json")

	resp, err := client.Do(req)
	if err != nil {
		return err
	}
	_, _ = io.Copy(io.Discard, resp.Body)
	_ = resp.Body.Close()
	if resp.StatusCode >= 200 && resp.StatusCode < 300 {
		return nil
	}
	return &HTTPError{StatusCode: resp.StatusCode}
}

// Send POSTs run to baseURL/api/v1/runs, retrying up to three times with
// exponential backoff. Each attempt times out after 5s. Request-build
// failures return immediately; everything else is retried.
func Send(ctx context.Context, baseURL, apiKey string, run Run, client *http.Client) error {
	var lastErr error
	for attempt := 1; attempt <= maxAttempts; attempt++ {
		if attempt > 1 {
			delay := retryBaseDelay << (attempt - 2)
			select {
			case <-ctx.Done():
				return fmt.Errorf("reporting run: %w", ctx.Err())
			case <-time.After(delay):
			}
		}

		err := SendOnce(ctx, baseURL, apiKey, run, client)
		if err == nil {
			return nil
		}
		var badRequest *requestError
		if errors.As(err, &badRequest) {
			return err
		}
		lastErr = err
	}
	return lastErr
}
