package report

import (
	"context"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func fastRetries(t *testing.T) {
	t.Helper()
	original := retryBaseDelay
	retryBaseDelay = time.Millisecond
	t.Cleanup(func() { retryBaseDelay = original })
}

func sampleRun(records *int64) Run {
	return Run{
		RunID:      "4f0c2a9e-6b1d-4c57-9a3e-2d7f1b8c5e10",
		Task:       "import-customers",
		StartedAt:  time.Date(2027, 1, 10, 2, 0, 0, 0, time.UTC),
		FinishedAt: time.Date(2027, 1, 10, 2, 3, 12, 0, time.UTC),
		ExitCode:   0,
		Records:    records,
	}
}

func TestSendPostsRunWithBearerAuth(t *testing.T) {
	fastRetries(t)
	var gotAuth, gotPath string
	var gotBody []byte
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotAuth = r.Header.Get("Authorization")
		gotPath = r.URL.Path
		gotBody, _ = io.ReadAll(r.Body)
		w.WriteHeader(http.StatusCreated)
	}))
	defer server.Close()

	records := int64(250)
	if err := Send(context.Background(), server.URL, "sekrit", sampleRun(&records), server.Client()); err != nil {
		t.Fatalf("Send: %v", err)
	}
	if gotAuth != "Bearer sekrit" {
		t.Fatalf("Authorization = %q, want Bearer sekrit", gotAuth)
	}
	if gotPath != "/api/v1/runs" {
		t.Fatalf("path = %q, want /api/v1/runs", gotPath)
	}
	var decoded map[string]any
	if err := json.Unmarshal(gotBody, &decoded); err != nil {
		t.Fatalf("decode body: %v", err)
	}
	if decoded["task"] != "import-customers" || decoded["exitCode"] != float64(0) || decoded["records"] != float64(250) {
		t.Fatalf("unexpected body: %s", gotBody)
	}
}

func TestSendOmitsNilRecords(t *testing.T) {
	fastRetries(t)
	var gotBody []byte
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotBody, _ = io.ReadAll(r.Body)
		w.WriteHeader(http.StatusOK)
	}))
	defer server.Close()

	if err := Send(context.Background(), server.URL, "k", sampleRun(nil), server.Client()); err != nil {
		t.Fatalf("Send: %v", err)
	}
	if strings.Contains(string(gotBody), "records") {
		t.Fatalf("nil records should be omitted, body: %s", gotBody)
	}
}

func TestSendRetriesTwiceThenSucceeds(t *testing.T) {
	fastRetries(t)
	attempts := 0
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		attempts++
		if attempts < 3 {
			w.WriteHeader(http.StatusInternalServerError)
			return
		}
		w.WriteHeader(http.StatusCreated)
	}))
	defer server.Close()

	if err := Send(context.Background(), server.URL, "k", sampleRun(nil), server.Client()); err != nil {
		t.Fatalf("Send: %v", err)
	}
	if attempts != 3 {
		t.Fatalf("attempts = %d, want 3", attempts)
	}
}

func TestSendGivesUpAfterThreeAttempts(t *testing.T) {
	fastRetries(t)
	attempts := 0
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		attempts++
		w.WriteHeader(http.StatusBadGateway)
	}))
	defer server.Close()

	err := Send(context.Background(), server.URL, "k", sampleRun(nil), server.Client())
	if err == nil {
		t.Fatalf("expected an error after exhausting retries")
	}
	if attempts != 3 {
		t.Fatalf("attempts = %d, want 3", attempts)
	}
}

func TestSendUnreachableAPIErrorDoesNotLeakKey(t *testing.T) {
	fastRetries(t)
	err := Send(context.Background(), "http://127.0.0.1:1", "top-secret-key", sampleRun(nil), http.DefaultClient)
	if err == nil {
		t.Fatalf("expected an error for an unreachable API")
	}
	if strings.Contains(err.Error(), "top-secret-key") {
		t.Fatalf("error leaks the API key: %v", err)
	}
}

func TestNewRunIDIsAUUID(t *testing.T) {
	id := NewRunID()
	if len(id) != 36 || id[14] != '4' || id[8] != '-' || id[13] != '-' || id[18] != '-' || !strings.ContainsRune("89ab", rune(id[19])) {
		t.Fatalf("NewRunID() = %q, want a version-4 UUID", id)
	}
	if NewRunID() == id {
		t.Fatalf("NewRunID() returned the same value twice")
	}
}
