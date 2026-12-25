package main

import (
	"encoding/json"
	"fmt"
	"math"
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
		p := &peer{id: id, room: "PUBLIC", send: make(chan any, 8), apron: make(chan *apronPacket, 32), done: make(chan struct{})}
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
			before := len(b.apron)
			h.ground(a, g, now)
			h.ground(a, g, now.Add(time.Millisecond*250))
			wanted := 0
			if tc == "parked" || tc == "taxiing" {
				wanted = 1
			}
			if len(b.apron)-before != wanted || len(a.apron) > 0 || len(c.apron) > 0 {
				t.Fatal("unexpected recipient, duplicate or wrong ground eligibility")
			}
			for len(b.apron) > 0 {
				<-b.apron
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

func TestGroundLimits(t *testing.T) {
	for _, nm := range []float64{actorNM, legacyNM, compactNM} {
		for _, p := range [][4]float64{{25, 55, 25, 55}, {0, 179.999, 0, -179.999}, {90, 1, 89.999, 70}, {25, 55, 26, 56},
			{0, 0, (nm - .000001) / earthRadiusNM * 180 / math.Pi, 0}, {0, 0, (nm + .000001) / earthRadiusNM * 180 / math.Pi, 0}} {
			if (distanceNm(p[0], p[1], p[2], p[3]) <= nm) != (haversine(p[0], p[1], p[2], p[3]) <= haversineLimit(nm)) {
				t.Fatal("wrong ground range", p, nm)
			}
		}
	}
}

func TestGroundCompactRange(t *testing.T) {
	h := newHub(t.TempDir())
	h.groundSync = true
	r := &room{members: map[string]*member{}}
	h.rooms["PUBLIC"] = r
	now := time.Now()
	add := func(id string, miles float64, compact bool) *peer {
		pos := testSample(7)
		pos.OnGround = true
		pos.GroundSpeedKnots = 12
		pos.Latitude += miles / 60
		p := &peer{id: id, room: "PUBLIC", position: pos, groundPosition: now, send: make(chan any, 8), apron: make(chan *apronPacket, 32)}
		r.members[id] = &member{ID: id, Online: true, Share: true, GroundSync: true, GroundDeltas: compact, peer: p}
		return p
	}
	a := add("a", 0, true)
	b := add("b", 3.9, true)
	old := add("old", .4, false)
	far := add("far", 4.1, true)
	oldfar := add("oldfar", 2, false)
	g := groundFrame{Items: []groundObject{}, Jets: []groundJet{}, Airport: "OMDB", Sequence: 7}
	h.ground(a, &g, now)
	if len(b.apron) != 1 || len(old.apron) != 1 || len(far.apron) != 0 || len(oldfar.apron) != 0 {
		t.Fatal("incorrect discovery rings")
	}
	a.position.Sequence = 10
	d := g
	d.Sequence = 10
	d.Basis = 7
	d.Moves = []int{1, 1, -1, 359}
	h.ground(a, &d, now.Add(time.Second))
	if len(b.apron) != 2 || len(old.apron) != 1 || len(far.apron) != 0 || len(oldfar.apron) != 0 {
		t.Fatal("delta sent outside negotiated ground range")
	}
	for _, bad := range [][]int{{-1, 0, 0, 1}, {44, 0, 0, 1}, {1, 0, 0, 360}, {1, 0, 0}, {1, 0, 0, 0, 1, 0, 0, 0}, {0, 1499, 1499, 90}} {
		d.Moves = bad
		if d.valid() {
			t.Fatal("invalid delta accepted", bad)
		}
	}
	d.Moves = nil
	d.Airport = "OMDB1"
	if d.valid() {
		t.Fatal("invalid airport accepted")
	}
	d.Airport = "OMDB"
	d.Basis = d.Sequence
	if d.valid() {
		t.Fatal("cyclic delta accepted")
	}
}

func TestGroundNegotiationAndRecovery(t *testing.T) {
	h := newHub(t.TempDir())
	h.groundSync = true
	server := httptest.NewServer(h.routes())
	defer server.Close()
	dial := func(id int, dist float64) *websocket.Conn {
		c, _, err := websocket.DefaultDialer.Dial("ws"+strings.TrimPrefix(server.URL, "http")+"/v1/session", nil)
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(func() { c.Close() })
		version := "1.1.19"
		if id != 4 && id != 6 {
			version = "1.1.21"
		}
		if id == 4 {
			version = "1.1.18"
		}
		err = c.WriteJSON(message{Type: "join", Protocol: 1, PublicRoom: true, ID: fmt.Sprintf("%032x", id),
			Token: strings.Repeat("x", 32), Name: fmt.Sprintf("Ground%d", id), Share: true, GroundSync: true,
			GroundDeltas: true, ClientVersion: version, Echo: time.Now().UnixMilli()})
		if err != nil || readType(t, c, "welcome")["groundDeltas"] != true {
			t.Fatal("Ground negotiation")
		}
		pos := testSample(1)
		pos.Latitude += dist / 60
		pos.OnGround = true
		pos.GroundSpeedKnots = 0
		if id == 5 {
			pos.GroundSpeedKnots = 12
		}
		c.WriteJSON(message{Type: "telemetry", Telemetry: pos})
		c.WriteJSON(message{Type: "ping"})
		readType(t, c, "pong")
		return c
	}
	a, b := dial(1, 0), dial(2, 3.8)
	near, old, taxi := dial(3, .1), dial(4, .05), dial(5, .1)
	legacy := dial(6, .1)
	f := groundFrame{Sequence: 1, Stand: "Gate B12", Airport: "OMDB", Items: []groundObject{{I: 5, M: "FSDT_BaggageWagon_Closed", X: 100}},
		Actors: []groundActor{{groundObject: groundObject{I: 91, M: "FSDT_Passenger_CASUAL_F_0002", H: 90}, Z: 46, A: 340}},
		Doors:  []int{0, 0, -190, 91, 1277, 100, 9, 0, -190, 91, 388, -1},
		Jets:   []groundJet{{Door: 1, Stage: 7, Parking: 592}}, Services: 32}
	a.WriteJSON(message{Type: "ground", Ground: &f})
	for _, c := range []*websocket.Conn{b, old, taxi} {
		base := readType(t, c, "ground")["ground"].(map[string]any)
		if base["airport"] != "OMDB" || base["actors"] != nil || base["doors"] != nil || len(base["items"].([]any)) != 1 {
			t.Fatal("wrong level of detail")
		}
	}
	full := readType(t, near, "ground")["ground"].(map[string]any)
	previous := readType(t, legacy, "ground")["ground"].(map[string]any)
	if previous["doors"] != nil || previous["actors"] == nil || full["doors"].([]any)[5] != float64(100) {
		t.Fatal("wrong ground detail negotiation")
	}
	if full["actors"].([]any)[0].(map[string]any)["a"] != float64(340) {
		t.Fatal("passenger animation missing")
	}
	time.Sleep(220 * time.Millisecond)
	pos := testSample(2)
	pos.OnGround = true
	pos.GroundSpeedKnots = 4
	a.WriteJSON(message{Type: "telemetry", Telemetry: pos})
	d := f
	d.Sequence = 2
	d.Items = []groundObject{}
	d.Moves = []int{0, 195, -4, 115}
	d.Basis = 1
	a.WriteJSON(message{Type: "ground", Ground: &d})
	received := readType(t, b, "ground")["ground"].(map[string]any)
	if received["basis"] != float64(1) || len(received["moves"].([]any)) != 4 || len(received["items"].([]any)) != 0 {
		t.Fatal("bad delta")
	}
	b.Close()
	b = dial(2, 3.8)
	time.Sleep(220 * time.Millisecond)
	pos.Sequence = 3
	pos.SampleTimeMs = time.Now().UnixMilli()
	a.WriteJSON(message{Type: "telemetry", Telemetry: pos})
	f.Sequence = 3
	a.WriteJSON(message{Type: "ground", Ground: &f})
	if readType(t, b, "ground")["ground"].(map[string]any)["sequence"] != float64(3) {
		t.Fatal("fresh frame missing on rejoin")
	}
}

func TestDoorBounds(t *testing.T) {
	for _, doors := range [][]int{{0}, {0, 0, 0, 0, 0, 0}, {1, 0, 1, 1, 1, 101}, {1, 1, 1, 1, 1, -2},
		{0, 3, 1, 1, 1, 0}, {1, 0, 1, 2, -8001, 0}, {1, 1, 2, 3, 4, 0, 1, 1, 2, 3, 4, 0}, make([]int, 150)} {
		g := groundFrame{Items: []groundObject{}, Sequence: 10, Doors: doors}
		if g.valid() {
			t.Fatal("invalid door array", doors)
		}
	}
}

func TestExteriorBounds(t *testing.T) {
	v := []int{65, 100, 100, 100, 0, 0, 0, 0, 0, 0, -121, 102, -27, 9999}
	if !validExterior(v) || validExterior(v[:13]) {
		t.Fatal("exterior length")
	}
	for i, bad := range map[int]int{0: 512, 1: 101, 9: -1, 10: 901, 13: -901} {
		b := append([]int(nil), v...)
		b[i] = bad
		if validExterior(b) {
			t.Fatal("invalid aircraft display sample", i)
		}
	}
}

func TestAnimatedApronSamples(t *testing.T) {
	a := groundActor{groundObject: groundObject{I: 26456, M: "FSDT_Passenger_CASUAL_F_0002", X: -68, Y: 16, H: 330}, Z: 46, A: 340}
	g := groundFrame{Items: []groundObject{{I: 1, M: "FSDT_Tug"}}, Sequence: 7, Actors: []groundActor{a}}
	v, err := json.Marshal(g)
	var read groundFrame
	if err != nil || json.Unmarshal(v, &read) != nil || !read.valid() || len(read.Actors) != 1 || read.Actors[0] != a {
		t.Fatal("actor pose lost")
	}
	for i := 0; i < 5; i++ {
		b := a
		switch i {
		case 0:
			b.I = 1
		case 1:
			b.M = "FSDT_Passenger_../"
		case 2:
			b.Z = 1001
		case 3:
			b.A = 99999
		case 4:
			b.H = 360
		}
		g.Actors = []groundActor{b}
		if g.valid() {
			t.Fatal("bad actor accepted", i)
		}
	}
	g.Actors = make([]groundActor, 13)
	if g.valid() {
		t.Fatal("excess actors")
	}
}
