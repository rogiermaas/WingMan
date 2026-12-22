package main

import (
	"io"
	"net"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestMonitor(t *testing.T) {
	var c counters
	err := parseHost(&c, []byte("cpu  1 2 3 4 5 6 7 8 9 10\ncpu0 123\ncpu1 456\n"), []byte("MemTotal: 1024 kB\nMemAvailable: 100 kB\n"), []byte("VmRSS: 4 kB\n"), []byte("lo: 512 0 0 0 0 0 0 0 512\neth0: 600 0 0 0 0 0 0 0 180\n"))
	if err != nil || c.cores != 2 || c.rss != 4096 || c.total != 36 || c.idle != 9 || c.hostTx != 180 || c.hostRx != 600 {
		t.Fatalf("%+v %v", c, err)
	}
	c.at = time.Now()
	a := c
	c.at = c.at.Add(time.Minute)
	c.cpuSeconds += 3
	c.total += 1200
	c.idle += 600
	c.tx += 120
	c.hostRx += 600
	p, ok := measure(a, c, 2)
	if !ok || p.RelayCPU != 2.5 || p.HostCPU != 50 || p.HostUsed != 924*1024 || p.RelayOut != 2 || p.HostIn != 10 || p.Pilots != 2 {
		t.Fatalf("%+v", p)
	}
	if _, ok := measure(c, a, 0); ok {
		t.Fatal("counter reset")
	}
	dir := t.TempDir()
	for i := 0; i < 3; i++ {
		p.Unix = c.at.AddDate(0, 0, i).Unix()
		if err := appendResource(dir, p); err != nil {
			t.Fatal(err)
		}
	}
	names, _ := os.ReadDir(dir)
	if len(names) != 2 {
		t.Fatal("retained old data")
	}
	if _, err := os.Stat(filepath.Join(dir, c.at.UTC().Format(time.DateOnly)+".jsonl")); !os.IsNotExist(err) {
		t.Fatal("oldest still exists")
	}
}

func TestCountedSocket(t *testing.T) {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	totals := new(traffic)
	peer, err := net.Dial("tcp", listener.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	defer peer.Close()
	c, err := (countedListener{listener, totals}).Accept()
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(2 * time.Second))
	peer.Write([]byte("abcd"))
	if _, err := io.ReadFull(c, make([]byte, 4)); err != nil {
		t.Fatal(err)
	}
	if _, err := c.Write([]byte("abc")); err != nil {
		t.Fatal(err)
	}
	if totals.rx.Load() != 4 || totals.tx.Load() != 3 {
		t.Fatal("wrong byte count")
	}
}
