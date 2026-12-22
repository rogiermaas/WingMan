package main

import (
	"bytes"
	"encoding/json"
	"errors"
	"log"
	"net"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync/atomic"
	"time"
)

// Count socket payloads, including upgraded WebSockets and downloads served
// by this process. No packet data, addresses or pilot identifiers are saved.
type traffic struct{ rx, tx atomic.Uint64 }
type countedListener struct {
	net.Listener
	totals *traffic
}
type countedConn struct {
	net.Conn
	totals *traffic
}

func (l countedListener) Accept() (net.Conn, error) {
	c, err := l.Listener.Accept()
	if err != nil {
		return nil, err
	}
	return countedConn{c, l.totals}, nil
}
func (c countedConn) Read(p []byte) (int, error) {
	n, err := c.Conn.Read(p)
	c.totals.rx.Add(uint64(n))
	return n, err
}
func (c countedConn) Write(p []byte) (int, error) {
	n, err := c.Conn.Write(p)
	c.totals.tx.Add(uint64(n))
	return n, err
}

type counters struct {
	at                     time.Time
	cpuSeconds             float64
	cores, total, idle     uint64
	rss, ram, available    uint64
	rx, tx, hostRx, hostTx uint64
}

func parseHost(c *counters, stat, mem, status, dev []byte) error {
	bad := errors.New("invalid Linux resource counters")
	cpu := strings.Fields(string(bytes.SplitN(stat, []byte("\n"), 2)[0]))
	if len(cpu) < 9 || cpu[0] != "cpu" {
		return bad
	}
	// guest time is already counted in user/nice.
	for i, field := range cpu[1:9] {
		n, err := strconv.ParseUint(field, 10, 64)
		if err != nil {
			return bad
		}
		c.total += n
		if i == 3 || i == 4 {
			c.idle += n
		}
	}
	c.cores = uint64(bytes.Count(stat, []byte("\ncpu")))
	if c.cores == 0 {
		return bad
	}
	for _, data := range [][]byte{mem, status} {
		for _, line := range strings.Split(string(data), "\n") {
			label, rest, _ := strings.Cut(line, ":")
			var dest *uint64
			switch label {
			case "MemTotal":
				dest = &c.ram
			case "MemAvailable":
				dest = &c.available
			case "VmRSS":
				dest = &c.rss
			default:
				continue
			}
			parts := strings.Fields(rest)
			if len(parts) != 2 || parts[1] != "kB" {
				return bad
			}
			n, err := strconv.ParseUint(parts[0], 10, 64)
			if err != nil {
				return bad
			}
			*dest = n * 1024
		}
	}
	if c.ram == 0 || c.available > c.ram || c.rss == 0 || !bytes.Contains(mem, []byte("MemAvailable:")) {
		return bad
	}
	for _, line := range strings.Split(string(dev), "\n") {
		name, rest, found := strings.Cut(line, ":")
		if !found || strings.TrimSpace(name) == "lo" {
			continue
		}
		fields := strings.Fields(rest)
		if len(fields) < 9 {
			return bad
		}
		rx, e1 := strconv.ParseUint(fields[0], 10, 64)
		tx, e2 := strconv.ParseUint(fields[8], 10, 64)
		if e1 != nil || e2 != nil {
			return bad
		}
		c.hostRx += rx
		c.hostTx += tx
	}
	return nil
}

func (t *traffic) read() (c counters, err error) {
	c.at = time.Now()
	c.rx, c.tx = t.rx.Load(), t.tx.Load()
	if c.cpuSeconds, err = processCPU(); err != nil {
		return
	}
	var data [4][]byte
	for i, path := range []string{"/proc/stat", "/proc/meminfo", "/proc/self/status", "/proc/net/dev"} {
		if data[i], err = os.ReadFile(path); err != nil {
			return
		}
	}
	err = parseHost(&c, data[0], data[1], data[2], data[3])
	return
}

type resourcePoint struct {
	Unix                               int64
	Pilots                             int
	RelayCPU, HostCPU                  float64
	RelayRSS, HostUsed, HostRAM        uint64
	RelayIn, RelayOut, HostIn, HostOut uint64
}

func measure(a, b counters, pilots int) (resourcePoint, bool) {
	seconds := b.at.Sub(a.at).Seconds()
	if seconds <= 0 || seconds > 90 || a.cores != b.cores || b.cores == 0 || b.total <= a.total || b.idle < a.idle ||
		b.idle-a.idle > b.total-a.total || b.cpuSeconds < a.cpuSeconds ||
		b.rx < a.rx || b.tx < a.tx || b.hostRx < a.hostRx || b.hostTx < a.hostTx {
		return resourcePoint{}, false
	}
	rate := func(n uint64) uint64 { return uint64(float64(n)/seconds + 0.5) }
	return resourcePoint{
		Unix: b.at.Unix(), Pilots: pilots,
		RelayCPU: 100 * (b.cpuSeconds - a.cpuSeconds) / seconds / float64(b.cores),
		HostCPU:  100 * float64((b.total-a.total)-(b.idle-a.idle)) / float64(b.total-a.total),
		RelayRSS: b.rss, HostRAM: b.ram, HostUsed: b.ram - b.available,
		RelayIn: rate(b.rx - a.rx), RelayOut: rate(b.tx - a.tx),
		HostIn: rate(b.hostRx - a.hostRx), HostOut: rate(b.hostTx - a.hostTx),
	}, true
}

// Append a single small line per minute. Keep two UTC days so the importer
// can recover a full day after a missed poll, including across midnight.
func appendResource(dir string, p resourcePoint) error {
	data, err := json.Marshal(p)
	if err != nil {
		return err
	}
	day := time.Unix(p.Unix, 0).UTC().Format(time.DateOnly)
	path := filepath.Join(dir, day+".jsonl")
	if _, err := os.Stat(path); os.IsNotExist(err) {
		if err := os.MkdirAll(dir, 0700); err != nil {
			return err
		}
		entries, err := os.ReadDir(dir)
		if err != nil {
			return err
		}
		cutoff := time.Unix(p.Unix, 0).UTC().AddDate(0, 0, -1).Format(time.DateOnly)
		for _, e := range entries {
			d, ok := strings.CutSuffix(e.Name(), ".jsonl")
			if _, err := time.Parse(time.DateOnly, d); ok && err == nil && d < cutoff && e.Type().IsRegular() {
				if err := os.Remove(filepath.Join(dir, e.Name())); err != nil {
					return err
				}
			}
		}
	}
	f, err := os.OpenFile(path, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	_, err = f.Write(append(data, '\n'))
	end := f.Close()
	if err != nil {
		return err
	}
	return end
}

func (h *hub) monitorResources(dir string, t *traffic) {
	ticker := time.NewTicker(time.Minute)
	defer ticker.Stop()
	prev, err := t.read()
	warned := false
	for range ticker.C {
		now, readErr := t.read()
		if readErr == nil && err == nil {
			h.mu.Lock()
			pilots := 0
			for _, room := range h.rooms {
				for _, member := range room.members {
					if member.peer != nil {
						pilots++
					}
				}
			}
			h.mu.Unlock()
			if p, ok := measure(prev, now, pilots); ok {
				if writeErr := appendResource(dir, p); writeErr != nil {
					if !warned {
						log.Printf("resource monitor: %v", writeErr)
					}
					warned = true
				} else {
					warned = false
				}
			}
		} else if readErr != nil && !warned {
			log.Printf("resource monitor: %v", readErr)
			warned = true
		}
		prev, err = now, readErr
	}
}
