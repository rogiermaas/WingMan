package main

import (
	"fmt"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/gorilla/websocket"
)

func TestMessageBudgetRecoversAfterNetworkJitter(t *testing.T) {
	var budget messageBudget
	now := time.Now()
	for i := 0; i < 32; i++ {
		if !budget.allow(now) {
			t.Fatal("short TCP burst rejected")
		}
	}
	if budget.allow(now) || budget.allow(now.Add(39*time.Millisecond)) || !budget.allow(now.Add(40*time.Millisecond)) {
		t.Fatal("expected 25/s sustained limit")
	}
}

func TestApronDiscovery(t *testing.T) {
	for _, tc := range []string{"nearby", "in flight", "far", "ground sync off", "queue busy", "follower"} {
		t.Run(tc, func(t *testing.T) {
			h := newHub("")
			h.groundSync = true
			now := time.Now()
			a := &peer{id: "a", room: "PUBLIC", send: make(chan any, 64), discovery: map[string]time.Time{"b": now.Add(-700 * time.Millisecond)}}
			b := &peer{id: "b", room: "PUBLIC", send: make(chan any, 64), position: testSample(1), last: now, groundPosition: now}
			r := &room{members: map[string]*member{
				"a": {ID: "a", Online: true, Share: true, GroundSync: true, peer: a},
				"b": {ID: "b", Online: true, Share: true, GroundSync: true, peer: b},
			}}
			h.rooms["PUBLIC"] = r
			s := testSample(1)
			s.OnGround = true
			s.GroundSpeedKnots = 8
			b.position.OnGround = true
			b.position.GroundSpeedKnots = 4
			switch tc {
			case "in flight":
				s.OnGround = false
			case "far":
				b.position.Latitude += .05
			case "ground sync off":
				r.members["b"].GroundSync = false
			case "queue busy":
				for i := 0; i < 16; i++ {
					b.send <- i
				}
			case "follower":
				r.members["b"].Lead = "a"
				a.discovery["b"] = now
			}
			before := len(b.send)
			if err := h.sample(a, s); err != nil {
				t.Fatal(err)
			}
			if (len(b.send) > before) != (tc == "nearby" || tc == "follower") {
				t.Fatal("incorrect discovery priority")
			}
		})
	}
}

func TestSocketReplacementResetsSequence(t *testing.T) {
	h := newHub(t.TempDir())
	server := httptest.NewServer(h.routes())
	defer server.Close()
	_, room := connectTest(t, server.URL, 1, "")
	viewer, _ := connectTest(t, server.URL, 2, room)
	replacement, _ := connectTest(t, server.URL, 1, room)
	if readType(t, viewer, "unavailable")["id"] != fmt.Sprintf("%032x", 1) {
		t.Fatal("missing reset")
	}
	if err := replacement.WriteJSON(message{Type: "telemetry", Telemetry: testSample(1)}); err != nil {
		t.Fatal(err)
	}
	readType(t, viewer, "telemetry")
	if err := replacement.WriteJSON(message{Type: "unavailable", Withdraw: true}); err != nil {
		t.Fatal(err)
	}
	if readType(t, viewer, "unavailable")["withdraw"] != true {
		t.Fatal("explicit withdrawal lost")
	}
}

func TestGroundGates(t *testing.T) {
	h := newHub(t.TempDir())
	h.groundSync = true
	r := &room{members: map[string]*member{}}
	h.rooms["PUBLIC"] = r
	now := time.Now()
	add := func(id string) *peer {
		p := &peer{id: id, room: "PUBLIC", send: make(chan any, 8), done: make(chan struct{})}
		r.members[id] = &member{ID: id, Online: true, Share: true, GroundSync: true, peer: p}
		return p
	}
	a, b, c := add("a"), add("b"), add("c")
	c.position = testSample(1)
	g := &groundFrame{Sequence: 1, Items: []groundObject{{I: 2, M: "FSDT_BaggageWagon_Closed", X: 11, Y: -20, H: 90}}, Services: 17, Stand: "Gate A23", Jets: []groundJet{{Door: 1, Stage: 7}}}
	for _, tc := range []string{"parked", "taxiing", "takeoff", "landing roll", "sender flying", "receiver flying", "unknown receiver", "paused", "accelerated", "private", "observer", "stale", "distant", "old client", "old sample", "backlog", "disabled"} {
		t.Run(tc, func(t *testing.T) {
			a.position = testSample(1)
			b.position = testSample(1)
			for _, p := range []*peer{a, b} {
				p.groundPosition = now
				p.position.GroundSpeedKnots = 0
				p.position.OnGround = true
				p.nextGround = time.Time{}
				p.groundSequence = 0
				m := r.members[p.id]
				m.GroundSync = true
				m.Share = true
			}
			h.groundSync = true
			switch tc {
			case "taxiing":
				b.position.GroundSpeedKnots = 22
			case "takeoff":
				a.position.GroundSpeedKnots = 51
			case "landing roll":
				b.position.GroundSpeedKnots = 60
			case "receiver flying":
				b.position.OnGround = false
			case "sender flying":
				a.position.OnGround = false
			case "unknown receiver":
				b.position = nil
			case "paused":
				b.position.Paused = true
			case "accelerated":
				a.position.SimRate = 2
			case "private":
				r.members["a"].Share = false
			case "observer":
				b.groundPosition = time.Time{}
			case "stale":
				a.groundPosition = now.Add(-2 * time.Second)
			case "distant":
				b.position.Longitude += 1
			case "old client":
				r.members["b"].GroundSync = false
			case "old sample":
				a.position.Sequence = 2
			case "disabled":
				h.groundSync = false
			case "backlog":
				for i := 0; i < 8; i++ {
					b.send <- nil
				}
			}
			before := len(b.send)
			h.ground(a, g, now)
			h.ground(a, g, now.Add(time.Millisecond*250))
			wanted := 0
			if tc == "parked" || tc == "taxiing" {
				wanted = 1
			}
			if len(b.send)-before != wanted || len(a.send) > 0 || len(c.send) > 0 {
				t.Fatal("unexpected recipient, duplicate or wrong ground eligibility")
			}
			for len(b.send) > 0 {
				<-b.send
			}
		})
	}
	for _, o := range []groundObject{{I: 1, M: "Airbus"}, {I: 1, M: "FSDT_../File"}, {I: 1, M: "FSDT_Truck", X: 2000}, {I: 1, M: "FSDT_Tug", H: 360}} {
		if (&groundFrame{Sequence: 1, Items: []groundObject{o}}).valid() {
			t.Fatal("accepted invalid item")
		}
	}
}

func TestGroundWebsocket(t *testing.T) {
	h := newHub(t.TempDir())
	h.groundSync = true
	server := httptest.NewServer(h.routes())
	defer server.Close()
	join := func(i int) *websocket.Conn {
		c, _, err := websocket.DefaultDialer.Dial("ws"+strings.TrimPrefix(server.URL, "http")+"/v1/session", nil)
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(func() { c.Close() })
		err = c.WriteJSON(message{Type: "join", Protocol: 1, PublicRoom: true, ID: fmt.Sprintf("%032x", i), Token: strings.Repeat("X", 32), Name: fmt.Sprintf("G%d", i), Share: true, GroundSync: true, Echo: time.Now().UnixMilli()})
		if err != nil || readType(t, c, "welcome")["groundSync"] != true {
			t.Fatal("handshake")
		}
		pos := testSample(1)
		pos.OnGround = true
		pos.GroundSpeedKnots = 2
		c.WriteJSON(message{Type: "telemetry", Telemetry: pos})
		c.WriteJSON(message{Type: "ping"})
		readType(t, c, "pong")
		return c
	}
	a, b := join(1), join(2)
	a.WriteJSON(message{Type: "ground", Ground: &groundFrame{Sequence: 1, Services: 256, Stand: "Gate 12", Items: []groundObject{{I: 31, M: "FSDT_Tug", X: 10}}, Jets: []groundJet{}}})
	data := readType(t, b, "ground")
	if data["id"] != fmt.Sprintf("%032x", 1) || data["ground"].(map[string]any)["stand"] != "Gate 12" {
		t.Fatal("missing gate")
	}
}
