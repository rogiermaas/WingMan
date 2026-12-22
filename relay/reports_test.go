package main

import (
	"archive/zip"
	"bytes"
	"encoding/json"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestConsentReport(t *testing.T) {
	h := newHub(t.TempDir())
	h.reports = t.TempDir()
	pilot := func() *peer { return &peer{send: make(chan any, 8), done: make(chan struct{})} }
	msg := message{Protocol: protocol, PublicRoom: true, ID: strings.Repeat("a", 32), Token: strings.Repeat("b", 64), Name: "Pilot", Echo: time.Now().UnixMilli()}
	p := pilot()
	if err := h.join(p, msg); err != nil {
		t.Fatal(err)
	}
	id := h.rooms["PUBLIC"].members[msg.ID].PilotID
	if !identifier.MatchString(id) || id == msg.ID {
		t.Fatal("server reference")
	}
	other := newHub(t.TempDir())
	msg.Name = "New name"
	if err := other.join(pilot(), msg); err != nil || other.rooms["PUBLIC"].members[msg.ID].PilotID != id {
		t.Fatal("ID changed after restart")
	}
	post := func(key, kind string, body []byte) int {
		r := httptest.NewRequest("POST", "/v1/diagnostics", bytes.NewReader(body))
		r.Header.Set("Authorization", "Bearer "+key)
		r.Header.Set("Content-Type", kind)
		res := httptest.NewRecorder()
		h.routes().ServeHTTP(res, r)
		return res.Code
	}
	valid, _ := json.Marshal(report{1, "1.1.10", [][]float64{make([]float64, 24)}, nil})
	if post(id, "application/json", valid) != 403 || post(p.reportKey, "application/json", []byte(`{"name":"Private"}`)) != 400 {
		t.Fatal("validation")
	}
	archive := func(name string) []byte {
		var b bytes.Buffer
		z := zip.NewWriter(&b)
		f, _ := z.Create(name)
		f.Write(valid)
		z.Close()
		return b.Bytes()
	}
	if post(p.reportKey, "application/zip", archive("../flight.json")) != 400 || post(p.reportKey, "application/zip", archive("flight.json")) != 201 || post(p.reportKey, "application/json", valid) != 403 {
		t.Fatal("archive or duplicate")
	}
	entries, _ := os.ReadDir(h.reports)
	if len(entries) != 1 {
		t.Fatal("report missing")
	}
	file := filepath.Join(h.reports, entries[0].Name())
	data, _ := os.ReadFile(file)
	if !bytes.Equal(data, valid) {
		t.Fatal("wrong stored report")
	}
	old := time.Now().Add(-15 * 24 * time.Hour)
	os.Chtimes(file, old, old)
	if err := h.expireReports(); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(file); !os.IsNotExist(err) {
		t.Fatal("retention")
	}
}

func TestCockpitEvents(t *testing.T) {
	v := report{2, "1.1.10", [][]float64{make([]float64, 24)}, nil}
	check := func(want bool) {
		t.Helper()
		data, _ := json.Marshal(v)
		_, err := normalizeReport(data, "application/json")
		if (err == nil) != want {
			t.Fatalf("valid=%v, error=%v", want, err)
		}
	}
	check(false)
	for i, n := range []int{15, 33, 36, 11, 21, 14, 9, 5, 21} {
		row := make([]float64, n)
		row[1], row[2] = 4, float64(i+1)
		v.Events = append(v.Events, row)
		check(true)
	}
	v.Schema = 1
	check(false)
	v.Schema = 2
	for _, bad := range [][]float64{nil, {0, 4, 2}, {-1, 4, 8, 2, 1}, {0, 10, 8, 2, 1}, {0, 1, 8.5, 2, 1}, {0, 1, 10, 2, 1}} {
		v.Events = [][]float64{bad}
		check(false)
	}
}
