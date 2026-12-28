// Package report sends run results to the Nilo API.
package report

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/json"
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

// Send POSTs run to baseURL/api/v1/runs with the Bearer key, retrying up to
// three times with exponential backoff. Each attempt times out after 5s.
// The API key is only ever placed in the Authorization header.
func Send(ctx context.Context, baseURL, apiKey string, run Run, client *http.Client) error {
	if client == nil {
		client = http.DefaultClient
	}
	body, err := json.Marshal(run)
	if err != nil {
		return fmt.Errorf("marshal run: %w", err)
	}
	url := strings.TrimRight(baseURL, "/") + "/api/v1/runs"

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

		attemptCtx, cancelAttempt := context.WithTimeout(ctx, attemptTimeout)
		req, err := http.NewRequestWithContext(attemptCtx, http.MethodPost, url, bytes.NewReader(body))
		if err != nil {
			cancelAttempt()
			return fmt.Errorf("build report request: %w", err)
		}
		req.Header.Set("Authorization", "Bearer "+apiKey)
		req.Header.Set("Content-Type", "application/json")

		resp, err := client.Do(req)
		if err != nil {
			lastErr = err
			cancelAttempt()
			continue
		}
		_, _ = io.Copy(io.Discard, resp.Body)
		_ = resp.Body.Close()
		cancelAttempt()
		if resp.StatusCode >= 200 && resp.StatusCode < 300 {
			return nil
		}
		lastErr = fmt.Errorf("report request failed with status %d", resp.StatusCode)
	}
	return lastErr
}
