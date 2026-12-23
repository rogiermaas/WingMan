package main

import (
	"bytes"
	"compress/gzip"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"strings"
	"sync"
	"time"
)

// A random session is scoped to one recording, independent of the pilot ID.
// A retry with the same session and part must have identical normalized data.
var sessionName = regexp.MustCompile("^[0-9a-f]{32}$")
var partName = regexp.MustCompile("^part-[0-9a-f]{32}-[0-9]{9}[.]json[.]gz$")

const maxPart = 256 << 10
const partBudget = 512 << 20

type diagnosticPart struct {
	Schema  int         `json:"schema"`
	Version string      `json:"version"`
	Session string      `json:"session"`
	Part    int         `json:"part"`
	Final   bool        `json:"final"`
	Samples [][]float64 `json:"samples"`
	Events  [][]float64 `json:"events"`
}

// Each new BestSpeed writer allocates over a MiB. Share the scratch
// buffers between uploads and allow the runtime to drop them when idle.
var partWriters = sync.Pool{New: func() any {
	z, _ := gzip.NewWriterLevel(io.Discard, gzip.BestSpeed)
	return z
}}

func decodePart(r io.Reader) (*diagnosticPart, []byte) {
	zip, err := gzip.NewReader(r)
	if err != nil {
		return nil, nil
	}
	defer zip.Close()
	return decodePartJSON(zip)
}

func decodePartJSON(r io.Reader) (*diagnosticPart, []byte) {
	raw, err := io.ReadAll(io.LimitReader(r, maxPart+1))
	if err != nil || len(raw) > maxPart || bytes.Contains(raw, []byte("null")) {
		return nil, nil
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	v := diagnosticPart{Part: -1}
	if dec.Decode(&v) != nil || dec.Decode(new(any)) != io.EOF || v.Schema != 3 ||
		!reportVersion.MatchString(v.Version) || !sessionName.MatchString(v.Session) || v.Part < 0 || v.Part > 999999999 ||
		v.Samples == nil || v.Events == nil || (!v.Final && len(v.Samples)+len(v.Events) == 0) ||
		len(v.Samples) > 7200 || len(v.Events) > 10000 || !validRows(v.Events, 14) {
		return nil, nil
	}
	for _, row := range v.Samples {
		if len(row) != 24 || row[0] < 0 {
			return nil, nil
		}
	}
	data, err := json.Marshal(v)
	if err != nil || len(data) > maxPart {
		return nil, nil
	}
	// Never retain user-supplied gzip headers, names or extra data.
	var b bytes.Buffer
	writer := partWriters.Get().(*gzip.Writer)
	writer.Reset(&b)
	defer func() {
		writer.Reset(io.Discard)
		partWriters.Put(writer)
	}()
	if _, err = writer.Write(data); err != nil || writer.Close() != nil {
		return nil, nil
	}
	return &v, b.Bytes()
}

func (h *hub) storePart(v *diagnosticPart, data []byte) int {
	h.reportMu.Lock()
	defer h.reportMu.Unlock()
	path := filepath.Join(h.reports, fmt.Sprintf("part-%s-%09d.json.gz", v.Session, v.Part))
	if existing, err := os.ReadFile(path); err == nil {
		if bytes.Equal(existing, data) {
			return http.StatusOK
		}
		return http.StatusConflict
	} else if !os.IsNotExist(err) {
		return http.StatusInsufficientStorage
	}
	if time.Now().After(h.recountAt) {
		if _, err := h.reportBytes(); err != nil {
			return http.StatusInsufficientStorage
		}
	}
	cost := int64(len(data)) + 4096
	if h.partBytes+cost > partBudget {
		return http.StatusInsufficientStorage
	}
	f, err := os.CreateTemp(h.reports, ".pending-*")
	if err != nil {
		return http.StatusInsufficientStorage
	}
	defer os.Remove(f.Name())
	_, err = f.Write(data)
	if err == nil {
		err = f.Sync()
	}
	if closeErr := f.Close(); err == nil {
		err = closeErr
	}
	if err != nil || os.Rename(f.Name(), path) != nil {
		return http.StatusInsufficientStorage
	}
	h.partBytes += cost
	dir, err := os.Open(h.reports)
	if err != nil {
		return http.StatusInsufficientStorage
	}
	defer dir.Close()
	if dir.Sync() != nil && runtime.GOOS != "windows" {
		return http.StatusInsufficientStorage
	}
	return http.StatusCreated
}

func (h *hub) acceptPart(w http.ResponseWriter, r *http.Request) {
	header := r.Header.Get("Authorization")
	if !strings.HasPrefix(header, "Bearer ") {
		w.WriteHeader(401)
		return
	}
	if h.claimReport(strings.TrimPrefix(header, "Bearer "), true) == nil {
		w.WriteHeader(403)
		return
	}
	decode := decodePart
	switch r.Header.Get("Content-Type") {
	case "application/gzip":
	case "application/json":
		decode = decodePartJSON
	default:
		w.WriteHeader(415)
		return
	}
	select {
	case reportSlots <- struct{}{}:
		defer func() { <-reportSlots }()
	default:
		w.WriteHeader(429)
		return
	}
	_ = http.NewResponseController(w).SetReadDeadline(time.Now().Add(18 * time.Second))
	part, body := decode(http.MaxBytesReader(w, r.Body, maxPart))
	if part == nil {
		w.WriteHeader(400)
		return
	}
	status := h.storePart(part, body)
	if status == 200 || status == 201 {
		w.Header().Set("WingMan-Receipt", fmt.Sprintf("%s-%09d", part.Session, part.Part))
		w.Header().Set("Cache-Control", "no-store")
	}
	w.WriteHeader(status)
}
