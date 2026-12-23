package main

import (
	"archive/zip"
	"bytes"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

// Only allow numeric diagnostic channels. Never extract a submitted filename
// or retain the uploaded archive, its comments, or any extra members.
const maxReport = 16 << 20

var reportSlots = make(chan struct{}, 2)

var reportName = regexp.MustCompile("^flight-[0-9A-F]{20}[.]json$")
var reportVersion = regexp.MustCompile("^[0-9]{1,5}([.][0-9]{1,5}){2,3}$")

type report struct {
	Schema  int         `json:"schema"`
	Version string      `json:"version"`
	Samples [][]float64 `json:"samples"`
	Events  [][]float64 `json:"events,omitempty"`
}

func normalizeReport(body []byte, kind string) ([]byte, error) {
	var reader io.Reader = bytes.NewReader(body)
	if kind == "application/zip" {
		z, err := zip.NewReader(bytes.NewReader(body), int64(len(body)))
		if err != nil || len(z.File) != 1 || z.File[0].Name != "flight.json" || z.File[0].UncompressedSize64 > maxReport || !z.File[0].Mode().IsRegular() {
			return nil, errors.New("invalid report archive")
		}
		file, err := z.File[0].Open()
		if err != nil {
			return nil, err
		}
		defer file.Close()
		reader = file
	} else if kind != "application/json" {
		return nil, errors.New("invalid format")
	}
	raw, err := io.ReadAll(io.LimitReader(reader, maxReport+1))
	if err != nil || len(raw) > maxReport {
		return nil, errors.New("report too large")
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	var v report
	if dec.Decode(&v) != nil || dec.Decode(new(any)) != io.EOF || (v.Schema != 1 && v.Schema != 2) || !reportVersion.MatchString(v.Version) || len(v.Samples) < 1 || len(v.Samples) > 7200 {
		return nil, errors.New("invalid report")
	}
	for _, row := range v.Samples {
		if len(row) != 24 {
			return nil, errors.New("invalid fields")
		}
	}
	if (v.Schema == 1) != (len(v.Events) == 0) || len(v.Events) > 90000 {
		return nil, errors.New("invalid event count")
	}
	if !validRows(v.Events, 9) {
		return nil, errors.New("invalid event")
	}
	out, err := json.Marshal(v)
	if len(out) > maxReport {
		return nil, errors.New("report too large")
	}
	return out, err
}
func validRows(rows [][]float64, maxKind int) bool {
	widths := [...]int{0, 15, 33, 36, 11, 21, 14, 9, 5, 21, 21, 22, 12, 6, 27}
	for _, row := range rows {
		if len(row) < 3 || row[0] < 0 || row[1] < 0 || row[1] > 9 || row[1] != float64(int(row[1])) ||
			row[2] < 1 || row[2] > float64(maxKind) || row[2] != float64(int(row[2])) || len(row) != widths[int(row[2])] {
			return false
		}
	}
	return true
}
func (h *hub) claimReport(key string, part bool) *peer {
	h.mu.Lock()
	defer h.mu.Unlock()
	if len(key) != 40 {
		return nil
	}
	for _, r := range h.rooms {
		for _, m := range r.members {
			p := m.peer
			if p != nil && (part || !p.reported) && subtle.ConstantTimeCompare([]byte(key), []byte(p.reportKey)) == 1 {
				if part {
					if time.Now().Before(p.nextPart) {
						return nil
					}
					p.nextPart = time.Now().Add(400 * time.Millisecond)
					return p
				}
				p.reported = true
				return p
			}
		}
	}
	return nil
}
func (h *hub) expireReports() error {
	h.reportMu.Lock()
	defer h.reportMu.Unlock()
	_, err := h.reportBytes()
	return err
}
func (h *hub) reportBytes() (int64, error) {
	entries, err := os.ReadDir(h.reports)
	if err != nil {
		return 0, err
	}
	var bytes, parts int64
	for _, entry := range entries {
		chunk := partName.MatchString(entry.Name())
		if (!chunk && !reportName.MatchString(entry.Name())) || !entry.Type().IsRegular() {
			continue
		}
		info, err := entry.Info()
		if os.IsNotExist(err) {
			continue
		} // an import finished during enumeration
		if err != nil {
			return 0, err
		}
		if time.Since(info.ModTime()) > 14*24*time.Hour {
			if err := os.Remove(filepath.Join(h.reports, entry.Name())); err != nil && !os.IsNotExist(err) {
				return 0, err
			}
		} else if chunk {
			parts += info.Size() + 4096
		} else {
			bytes += info.Size() + 4096
		}
	}
	h.partBytes = parts
	h.recountAt = time.Now().Add(time.Minute)
	return bytes, nil
}
func (h *hub) saveReport(data []byte) error {
	h.reportMu.Lock()
	defer h.reportMu.Unlock()
	size, err := h.reportBytes()
	if err != nil {
		return err
	}
	if size+int64(len(data))+4096 > 100<<20 {
		return errors.New("storage full")
	}
	file, err := os.CreateTemp(h.reports, ".pending-*")
	if err != nil {
		return err
	}
	defer os.Remove(file.Name())
	_, err = file.Write(data)
	if err == nil {
		err = file.Sync()
	}
	if closeErr := file.Close(); err == nil {
		err = closeErr
	}
	if err != nil {
		return err
	}
	return os.Rename(file.Name(), filepath.Join(h.reports, "flight-"+randomCode()+".json"))
}
func (h *hub) acceptReport(w http.ResponseWriter, r *http.Request) {
	header := r.Header.Get("Authorization")
	if !strings.HasPrefix(header, "Bearer ") {
		w.WriteHeader(401)
		return
	}
	p := h.claimReport(strings.TrimPrefix(header, "Bearer "), false)
	if p == nil {
		w.WriteHeader(403)
		return
	}
	saved := false
	defer func() {
		if !saved {
			h.mu.Lock()
			p.reported = false
			h.mu.Unlock()
		}
	}()
	select {
	case reportSlots <- struct{}{}:
		defer func() { <-reportSlots }()
	default:
		w.WriteHeader(http.StatusTooManyRequests)
		return
	}
	_ = http.NewResponseController(w).SetReadDeadline(time.Now().Add(15 * time.Second))
	body, err := io.ReadAll(http.MaxBytesReader(w, r.Body, maxReport))
	if err != nil {
		w.WriteHeader(413)
		return
	}
	data, err := normalizeReport(body, strings.TrimSpace(strings.Split(r.Header.Get("Content-Type"), ";")[0]))
	if err != nil {
		w.WriteHeader(400)
		return
	}
	if h.saveReport(data) != nil {
		w.WriteHeader(507)
		return
	}
	saved = true
	w.WriteHeader(http.StatusCreated)
}
