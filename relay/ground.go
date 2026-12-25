package main

import (
	"encoding/json"
	"math"
	"regexp"
	"sync"
	"time"
)

// Optional visual data must not block a valid flight position.
func validExterior(values []int) bool {
	if len(values) != 14 {
		return false
	}
	for i, v := range values {
		if v == 9999 {
			continue
		}
		if i == 0 && v & ^0x1df != 0 || i >= 1 && i < 10 && (v < 0 || v > 100) || i >= 10 && (v < -900 || v > 900) {
			return false
		}
	}
	return true
}

// No arbitrary object data, scripts, paths or model files. X and Y are decimetres
// east and north of the matching aircraft sample. H is true heading in degrees.
type groundObject struct {
	I uint32 `json:"i"`
	M string `json:"m"`
	X int    `json:"x"`
	Y int    `json:"y"`
	H int    `json:"h"`
}

// Animated people and equipment are independent of the vehicle delta baseline.
type groundActor struct {
	groundObject
	Z int `json:"z"`
	A int `json:"a"`
}
type groundJet struct {
	X       int `json:"x"`
	Y       int `json:"y"`
	Door    int `json:"door"`
	Stage   int `json:"stage"`
	Parking int `json:"parking"`
}
type groundFrame struct {
	Doors    []int          `json:"doors,omitempty"`
	Actors   []groundActor  `json:"actors,omitempty"`
	Airport  string         `json:"airport,omitempty"`
	Basis    int64          `json:"basis,omitempty"`
	Moves    []int          `json:"moves,omitempty"`
	Stand    string         `json:"stand"`
	Jets     []groundJet    `json:"jets"`
	Sequence int64          `json:"sequence"`
	Items    []groundObject `json:"items"`
	Services int            `json:"services"`
}

var groundTitle = regexp.MustCompile(`^FSDT_[A-Za-z0-9_+(). -]{1,91}$`)
var groundStand = regexp.MustCompile(`^[A-Za-z0-9 ().-]{0,32}$`)
var groundAirport = regexp.MustCompile(`^[A-Za-z0-9]{4}$`)

func (g *groundFrame) valid() bool {
	if g == nil || g.Sequence <= 0 || g.Items == nil || len(g.Items) > 44 || g.Services < 0 || g.Services > 262143 {
		return false
	}
	if len(g.Jets) > 4 || !groundStand.MatchString(g.Stand) || (g.Airport != "" && !groundAirport.MatchString(g.Airport)) {
		return false
	}
	// Each move is an index and an absolute pose against one full snapshot.
	// Never keep per-user vehicle history on the relay.
	if g.Basis != 0 {
		if g.Basis < 1 || g.Basis >= g.Sequence || len(g.Items) != 0 || len(g.Moves) > 44*4 || len(g.Moves)%4 != 0 {
			return false
		}
		prev := -1
		for i := 0; i < len(g.Moves); i += 4 {
			n, x, y, h := g.Moves[i], g.Moves[i+1], g.Moves[i+2], g.Moves[i+3]
			if n <= prev || n >= 44 || x < -1500 || x > 1500 || y < -1500 || y > 1500 || x*x+y*y > 1500*1500 || h < 0 || h >= 360 {
				return false
			}
			prev = n
		}
	} else if len(g.Moves) > 0 {
		return false
	}
	for _, j := range g.Jets {
		if j.X < -1500 || j.X > 1500 || j.Y < -1500 || j.Y > 1500 || j.Door < -1 || j.Door > 255 || j.Stage < 1 || j.Stage > 7 || j.Parking < 0 || j.Parking > 65535 {
			return false
		}
	}
	if len(g.Actors) > 12 || len(g.Doors) > 24*6 || len(g.Doors)%6 != 0 {
		return false
	}
	last := -1
	for i := 0; i < len(g.Doors); i += 6 {
		d := g.Doors[i : i+6]
		if d[0] <= last || d[0] > 255 || d[1] < 0 || d[1] > 2 ||
			d[2] < -1500 || d[2] > 1500 || d[3] < -1500 || d[3] > 1500 ||
			d[4] < -8000 || d[4] > 8000 || d[5] < -1 || d[5] > 100 ||
			(d[2] == 0 && d[3] == 0 && d[4] == 0) {
			return false
		}
		last = d[0]
	}
	seen := make(map[uint32]bool, len(g.Items)+len(g.Actors))
	for _, a := range g.Actors {
		if a.I == 0 || seen[a.I] || a.X < -1500 || a.X > 1500 || a.Y < -1500 || a.Y > 1500 ||
			a.X*a.X+a.Y*a.Y > 2250000 || a.H < 0 || a.H >= 360 || a.Z < -20 || a.Z > 1000 ||
			a.A < 0 || a.A > 16384 || len(a.M) > 72 || !groundTitle.MatchString(a.M) {
			return false
		}
		seen[a.I] = true
	}
	for _, o := range g.Items {
		if o.I == 0 || seen[o.I] || o.X < -1500 || o.X > 1500 || o.Y < -1500 || o.Y > 1500 || o.X*o.X+o.Y*o.Y > 1500*1500 || o.H < 0 || o.H >= 360 || !groundTitle.MatchString(o.M) {
			return false
		}
		seen[o.I] = true
	}
	return true
}

// Ground distribution only needs a radius comparison, no inverse trig per peer.
const actorNM, legacyNM, compactNM = .35, 1.5, 4.

func haversineLimit(nm float64) float64 {
	v := math.Sin(nm / (2 * earthRadiusNM))
	return v * v
}

var actorLimit, legacyLimit, compactLimit = haversineLimit(actorNM), haversineLimit(legacyNM), haversineLimit(compactNM)

func groundRange(a, b *member) float64 {
	if a.GroundDeltas && b.GroundDeltas {
		return compactNM
	}
	return legacyNM
}

func onApron(m *member, now time.Time) bool {
	if m == nil || !m.Online || !m.Share || !m.GroundSync || m.peer == nil || m.peer.position == nil {
		return false
	}
	age := now.Sub(m.peer.groundPosition)
	t := m.peer.position
	return t.OnGround && !t.Paused && t.SimRate == 1 && t.GroundSpeedKnots <= 45 && age >= 0 && age <= 1500*time.Millisecond
}

// One encoding per detail level, shared across all recipients. The writer
// serializes outside the hub lock. Never mutate the source after enqueueing.
type apronPacket struct {
	at     time.Time
	encode func() ([]byte, error)
}

func newApronPacket(p *peer, g *groundFrame) *apronPacket {
	msg := struct {
		Type       string       `json:"type"`
		ID         string       `json:"id"`
		ServerTime int64        `json:"serverTimeMs"`
		Latitude   float64      `json:"latitude"`
		Longitude  float64      `json:"longitude"`
		Ground     *groundFrame `json:"ground"`
	}{"ground", p.id, p.groundPosition.UnixMilli(), p.position.Latitude, p.position.Longitude, g}
	return &apronPacket{p.groundPosition, sync.OnceValues(func() ([]byte, error) { return json.Marshal(msg) })}
}

// Best effort only. Never retain these packets or disconnect a slow peer for
// missing scenery. Always use server-known identity, origin, room and time.
func (h *hub) ground(p *peer, g *groundFrame, now time.Time) {
	if !h.groundSync || !g.valid() {
		return
	}
	h.mu.Lock()
	defer h.mu.Unlock()
	r := h.rooms[p.room]
	if r == nil {
		return
	}
	from := r.members[p.id]
	if !onApron(from, now) || from.peer != p || now.Before(p.nextGround) || g.Sequence != p.position.Sequence || g.Sequence <= p.groundSequence || (g.Basis != 0 && !from.GroundDeltas) {
		return
	}
	p.nextGround = now.Add(200 * time.Millisecond)
	p.groundSequence = g.Sequence
	src := p.position
	var full, animated, basic *apronPacket
	for id, m := range r.members {
		if id == p.id || !onApron(m, now) || (g.Basis != 0 && !m.GroundDeltas) || len(m.peer.send)*4 >= 3*cap(m.peer.send) || len(m.peer.apron) >= cap(m.peer.apron) {
			continue
		}
		dest := m.peer.position
		distance := haversine(src.Latitude, src.Longitude, dest.Latitude, dest.Longitude)
		limit := legacyLimit
		if from.GroundDeltas && m.GroundDeltas {
			limit = compactLimit
		}
		if distance > limit {
			continue
		}
		var out *apronPacket
		close := distance <= actorLimit && src.GroundSpeedKnots < 1.5 && dest.GroundSpeedKnots < 1.5
		if close && len(g.Doors) > 0 && p.acceptDoors && m.peer.acceptDoors {
			if full == nil {
				full = newApronPacket(p, g)
			}
			out = full
		} else if close && len(g.Actors) > 0 && p.acceptActors && m.peer.acceptActors {
			if animated == nil {
				base := *g
				base.Doors = nil
				animated = newApronPacket(p, &base)
			}
			out = animated
		} else {
			if basic == nil {
				base := *g
				base.Actors = nil
				base.Doors = nil
				basic = newApronPacket(p, &base)
			}
			out = basic
		}
		select {
		case m.peer.apron <- out:
		default:
		}
	}
}
