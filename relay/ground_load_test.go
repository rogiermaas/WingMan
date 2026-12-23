package main

// WINGMAN_APRON_LOAD=1 go test -run TestApronLoad -count=1 -v
// Real WebSockets, only on the local loopback interface. No live pilot IDs.
import (
	"encoding/json"
	"fmt"
	"net/http/httptest"
	"os"
	"sort"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/gorilla/websocket"
)

func TestApronLoad(t *testing.T) {
	if os.Getenv("WINGMAN_APRON_LOAD") != "1" {
		t.Skip("opt-in loopback load test")
	}
	for _, n := range []int{2, 16, 32} {
		for _, count := range []int{0, 12} {
			t.Run(fmt.Sprintf("%d-pilots-%d-actors", n, count), func(t *testing.T) {
				h := newHub(t.TempDir())
				h.groundSync = true
				server := httptest.NewServer(h.routes())
				defer server.Close()
				cs := make([]*websocket.Conn, n)
				var packets, bytesOut, complete, rejected atomic.Int64
				var firstError atomic.Value
				const ticks = 60
				var started [ticks + 1]atomic.Int64
				delays := make(chan int64, ticks)
				base := time.Now()
				for i := range cs {
					c, _, e := websocket.DefaultDialer.Dial("ws"+strings.TrimPrefix(server.URL, "http")+"/v1/session", nil)
					if e != nil {
						t.Fatal(e)
					}
					defer c.Close()
					cs[i] = c
					if e = c.WriteJSON(message{Type: "join", Protocol: 1, PublicRoom: true, ID: fmt.Sprintf("%032x", i+1), Token: strings.Repeat("X", 32), Name: fmt.Sprintf("Apron%d", i), Share: true, GroundSync: true, GroundDeltas: true, ClientVersion: "1.1.19", Echo: time.Now().UnixMilli()}); e != nil {
						t.Fatal(e)
					}
					readType(t, c, "welcome")
					if i == 1 {
						if e = c.WriteJSON(message{Type: "configure", Share: true, Lead: fmt.Sprintf("%032x", 1)}); e != nil {
							t.Fatal(e)
						}
						readType(t, c, "configured")
					}
					seed := testSample(1)
					seed.OnGround = true
					seed.GroundSpeedKnots = 0
					seed.Latitude += float64(i%6) * .0006
					seed.Longitude += float64(i/6) * .001
					if err := c.WriteJSON(message{Type: "telemetry", Telemetry: seed}); err != nil {
						t.Fatal(err)
					}
					if err := c.WriteJSON(message{Type: "ping"}); err != nil {
						t.Fatal(err)
					}
					readType(t, c, "pong")
					if err := c.SetReadDeadline(time.Time{}); err != nil {
						t.Fatal(err)
					}
					go func(index int, ws *websocket.Conn) {
						for {
							_, data, e := ws.ReadMessage()
							if e != nil {
								return
							}
							stamp := time.Since(base).Nanoseconds()
							var v struct {
								Type, ID  string
								Telemetry struct{ Sequence int }
							}
							if json.Unmarshal(data, &v) != nil {
								return
							}
							if v.Type == "error" {
								if rejected.Add(1) == 1 {
									firstError.Store(string(data))
								}
								continue
							}
							if v.Type == "ground" {
								packets.Add(1)
								bytesOut.Add(int64(len(data)))
								if strings.Contains(string(data), "FSDT_Passenger_") {
									complete.Add(1)
								}
							}
							if index == 1 && v.Type == "telemetry" && v.ID == fmt.Sprintf("%032x", 1) && v.Telemetry.Sequence > 1 && v.Telemetry.Sequence <= ticks+1 {
								delays <- stamp - started[v.Telemetry.Sequence-1].Load()
							}
						}
					}(i, c)
				}
				start := time.Now()
				for tick := 1; tick <= ticks; tick++ {
					time.Sleep(100 * time.Millisecond)
					for i, c := range cs {
						s := testSample(int64(tick + 1))
						s.OnGround = true
						s.GroundSpeedKnots = 0
						s.Latitude += float64(i%6) * .0006
						s.Longitude += float64(i/6) * .001
						if i == 0 {
							started[tick].Store(time.Since(base).Nanoseconds())
						}
						if err := c.WriteJSON(message{Type: "telemetry", Telemetry: s}); err != nil {
							t.Fatal(err)
						}
						if (tick+i-1)%3 != 0 {
							continue
						}
						g := groundFrame{Items: []groundObject{}, Jets: []groundJet{}, Airport: "OMDB", Sequence: int64(tick + 1), Stand: "Gate H 2", Services: 16}
						for j := 0; j < 6; j++ {
							g.Items = append(g.Items, groundObject{I: uint32(212345678 + j), M: "FSDT_BaggageWagon_Closed", X: j * 15, Y: 133, H: 287})
						}
						for j := 0; j < count; j++ {
							g.Actors = append(g.Actors, groundActor{groundObject: groundObject{I: uint32(233177097 + j), M: "FSDT_Passenger_CASUAL_F_0002", X: -231 + 10*j + tick, Y: 184, H: 260}, Z: 46, A: 340 + j})
						}
						if err := c.WriteJSON(message{Type: "ground", Ground: &g}); err != nil {
							t.Fatal(err)
						}
					}
				}
				elapsed := time.Since(start).Seconds()
				time.Sleep(550 * time.Millisecond)
				t.Logf("elapsed=%.2fs, errors=%d, first=%v", elapsed, rejected.Load(), firstError.Load())
				received := len(delays)
				if received == 0 || packets.Load() == 0 {
					t.Fatal("no telemetry or ground messages")
				}
				values := make([]int64, received)
				for i := range values {
					values[i] = <-delays
				}
				sort.Slice(values, func(i, j int) bool { return values[i] < values[j] })
				t.Logf("telemetry=%d/%d p50=%.3fms p95=%.3fms max=%.3fms ground=%d/%d withActors=%d payload=%.2fKiB/s", received, ticks, float64(values[(received-1)/2])/1e6, float64(values[(received*95+99)/100-1])/1e6, float64(values[received-1])/1e6, packets.Load(), int64(ticks/3*n*(n-1)), complete.Load(), float64(bytesOut.Load())/1024/elapsed)
				if rejected.Load() != 0 || received != ticks || count != 0 && complete.Load() != packets.Load() {
					t.Fatal("missing telemetry or actor data")
				}
			})
		}
	}
}
