package main

import (
	"regexp"
	"time"
)

// No arbitrary object data, scripts, paths or model files. X and Y are decimetres
// east and north of the matching aircraft sample. H is true heading in degrees.
type groundObject struct {
	I uint32 `json:"i"`
	M string `json:"m"`
	X int    `json:"x"`
	Y int    `json:"y"`
	H int    `json:"h"`
}
type groundJet struct {
	X       int `json:"x"`
	Y       int `json:"y"`
	Door    int `json:"door"`
	Stage   int `json:"stage"`
	Parking int `json:"parking"`
}
type groundFrame struct {
	Stand    string         `json:"stand"`
	Jets     []groundJet    `json:"jets"`
	Sequence int64          `json:"sequence"`
	Items    []groundObject `json:"items"`
	Services int            `json:"services"`
}

var groundTitle = regexp.MustCompile(`^FSDT_[A-Za-z0-9_+(). -]{1,91}$`)
var groundStand = regexp.MustCompile(`^[A-Za-z0-9 ().-]{0,32}$`)

func (g *groundFrame) valid() bool {
	if g == nil || g.Sequence <= 0 || g.Items == nil || len(g.Items) > 44 || g.Services < 0 || g.Services > 262143 {
		return false
	}
	if len(g.Jets) > 4 || !groundStand.MatchString(g.Stand) {
		return false
	}
	for _, j := range g.Jets {
		if j.X < -1500 || j.X > 1500 || j.Y < -1500 || j.Y > 1500 || j.Door < -1 || j.Door > 255 || j.Stage < 1 || j.Stage > 7 || j.Parking < 0 || j.Parking > 65535 {
			return false
		}
	}
	seen := make(map[uint32]bool, len(g.Items))
	for _, o := range g.Items {
		if o.I == 0 || seen[o.I] || o.X < -1500 || o.X > 1500 || o.Y < -1500 || o.Y > 1500 || o.X*o.X+o.Y*o.Y > 1500*1500 || o.H < 0 || o.H >= 360 || !groundTitle.MatchString(o.M) {
			return false
		}
		seen[o.I] = true
	}
	return true
}

func onApron(m *member, now time.Time) bool {
	if m == nil || !m.Online || !m.Share || !m.GroundSync || m.peer == nil || m.peer.position == nil {
		return false
	}
	age := now.Sub(m.peer.groundPosition)
	t := m.peer.position
	return t.OnGround && !t.Paused && t.SimRate == 1 && t.GroundSpeedKnots <= 45 && age >= 0 && age <= 1500*time.Millisecond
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
	if !onApron(from, now) || from.peer != p || now.Before(p.nextGround) || g.Sequence != p.position.Sequence || g.Sequence <= p.groundSequence {
		return
	}
	p.nextGround = now.Add(200 * time.Millisecond)
	p.groundSequence = g.Sequence
	src := p.position
	packet := map[string]any{"type": "ground", "id": p.id, "serverTimeMs": p.groundPosition.UnixMilli(), "latitude": src.Latitude, "longitude": src.Longitude, "ground": g}
	for id, m := range r.members {
		if id == p.id || !onApron(m, now) {
			continue
		}
		dest := m.peer.position
		if distanceNm(src.Latitude, src.Longitude, dest.Latitude, dest.Longitude) > 1.5 || len(m.peer.send) >= 8 {
			continue
		}
		select {
		case m.peer.send <- packet:
		default:
		}
	}
}
