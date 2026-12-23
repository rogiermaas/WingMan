package main

import (
	"archive/zip"
	"bytes"
	"compress/gzip"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func BenchmarkPart(b *testing.B) {
	v := diagnosticPart{3, "1.1.13", strings.Repeat("c", 32), 0, false, [][]float64{}, [][]float64{}}
	for i := 0; i < 10; i++ {
		v.Samples = append(v.Samples, make([]float64, 24))
	}
	for i := 0; i < 160; i++ {
		row := make([]float64, 22)
		row[0], row[1], row[2], row[3] = float64(i*60), 4, 11, 245.5+float64(i)/10
		v.Events = append(v.Events, row)
	}
	var buf bytes.Buffer
	z := gzip.NewWriter(&buf)
	json.NewEncoder(z).Encode(v)
	z.Close()
	b.ReportAllocs()
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		if part, _ := decodePart(bytes.NewReader(buf.Bytes())); part == nil {
			b.Fatal("invalid fixture")
		}
	}
}

func TestNormalizedPartsMatchAcrossUploads(t *testing.T) {
	// Pre-1.1.13 relays used a fresh writer for every part. Retried parts must
	// still compare byte-for-byte, even after another pilot used the buffer.
	for i, size := range []int{1, 1500, 3, 0, 1} {
		v := diagnosticPart{3, "1.1.12", strings.Repeat("a", 32), i, true, [][]float64{}, [][]float64{}}
		for j := 0; j < size; j++ {
			row := make([]float64, 24)
			row[0], row[1] = float64(j), float64(j*i)
			v.Samples = append(v.Samples, row)
		}
		raw, _ := json.Marshal(v)
		var legacy bytes.Buffer
		writer, _ := gzip.NewWriterLevel(&legacy, gzip.BestSpeed)
		writer.Write(raw)
		writer.Close()
		part, normalized := decodePartJSON(bytes.NewReader(raw))
		if part == nil || !bytes.Equal(legacy.Bytes(), normalized) {
			t.Fatalf("different normalized data on upload %d", i)
		}
	}
}

func TestParts(t *testing.T) {
	h := newHub(t.TempDir())
	h.reports = t.TempDir()
	p := &peer{send: make(chan any, 8), done: make(chan struct{})}
	if err := h.join(p, message{Protocol: protocol, PublicRoom: true, ID: strings.Repeat("c", 32), Token: strings.Repeat("d", 64), Name: "Test", Echo: time.Now().UnixMilli()}); err != nil {
		t.Fatal(err)
	}
	welcome := (<-p.send).(map[string]any)
	if welcome["diagnosticParts"] != true || welcome["apronDiagnostics"] != true {
		t.Fatal("missing capability")
	}
	v := diagnosticPart{3, "1.1.11", strings.Repeat("c", 32), 0, false, [][]float64{make([]float64, 24)}, [][]float64{}}
	for i, n := range []int{21, 22, 12, 6, 27} {
		row := make([]float64, n)
		row[2] = float64(i + 10)
		v.Events = append(v.Events, row)
	}
	plain := false
	send := func(key string, expected int, custom []byte) {
		t.Helper()
		var b bytes.Buffer
		z := gzip.NewWriter(&b)
		if custom != nil {
			z.Write(custom)
		} else {
			json.NewEncoder(z).Encode(v)
		}
		z.Close()
		media := "application/gzip"
		if plain {
			media = "application/json"
			b.Reset()
			if custom == nil {
				json.NewEncoder(&b).Encode(v)
			} else {
				b.Write(custom)
			}
		}
		r := httptest.NewRequest("POST", "/v1/diagnostics/parts", &b)
		r.Header.Set("Authorization", "Bearer "+key)
		r.Header.Set("Content-Type", media)
		res := httptest.NewRecorder()
		p.nextPart = time.Time{}
		h.routes().ServeHTTP(res, r)
		if res.Code != expected {
			t.Fatalf("expected %d, got %d", expected, res.Code)
		}
		if expected == http.StatusCreated && res.Header().Get("WingMan-Receipt") == "" {
			t.Fatal("no receipt")
		}
	}
	send("wrong", 403, nil)
	send(p.reportKey, 400, bytes.Repeat([]byte("1"), maxPart+1))
	send(p.reportKey, 400, []byte(`{"name":"unwanted"}`))
	send(p.reportKey, 201, nil)
	send(p.reportKey, 200, nil)
	plain = true
	send(p.reportKey, 200, nil)
	send(p.reportKey, 400, append(bytes.Repeat([]byte(" "), maxPart), '{'))
	send(p.reportKey, 400, []byte(`{"name":"unwanted"}`))
	v.Samples[0][1] = 2
	send(p.reportKey, 409, nil)
	v.Part = 1
	v.Session = "../../escape"
	send(p.reportKey, 400, nil)
	v.Session = strings.Repeat("c", 32)
	v.Events[0][2] = 14
	send(p.reportKey, 400, nil)
	v.Events = [][]float64{}
	v.Samples = [][]float64{}
	v.Final = true
	send(p.reportKey, 201, nil)
	plain = false
	send(p.reportKey, 200, nil)
	if p.reported {
		t.Fatal("stream consumed manual consent key")
	}
	entries, _ := os.ReadDir(h.reports)
	if len(entries) != 2 {
		t.Fatal("retry duplicated data")
	}
	for _, e := range entries {
		path := filepath.Join(h.reports, e.Name())
		f, err := os.Open(path)
		if err != nil {
			t.Fatal(err)
		}
		value, _ := decodePart(f)
		f.Close()
		if value == nil || !partName.MatchString(e.Name()) {
			t.Fatal("bad part")
		}
		old := time.Now().Add(-15 * 24 * time.Hour)
		os.Chtimes(path, old, old)
	}
	if err := h.expireReports(); err != nil || h.partBytes != 0 {
		t.Fatal("part retention")
	}
	h.partBytes = partBudget
	send(p.reportKey, 507, nil)
}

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
