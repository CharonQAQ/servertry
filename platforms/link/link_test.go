package main

import (
	"bytes"
	"net"
	"strings"
	"testing"
	"time"
)

func TestDiscovery(t *testing.T) {
	local := &net.IPNet{IP: net.IPv4(192, 168, 4, 8), Mask: net.CIDRMask(24, 32)}
	a := &net.UDPAddr{IP: net.IPv4(192, 168, 4, 9), Port: port}
	key := strings.Repeat("A", 64)
	data := []byte("servertry/1|" + key + "|41731|studio-Mouse")
	p, ok := parse(data, a, local, "")
	if !ok || p.key != key {
		t.Fatal("discovery")
	}
	if _, ok = parse(data, a, local, key); ok {
		t.Fatal("self")
	}
	if _, ok = parse(append(data, '|'), a, local, ""); ok {
		t.Fatal("injection")
	}
	a.IP = net.IPv4(192, 168, 5, 9)
	if _, ok = parse(data, a, local, ""); ok {
		t.Fatal("off subnet")
	}
	s := newService()
	defer s.cancel()
	p.seen = time.Now().Add(-10 * time.Second)
	s.peers[p.ip] = p
	if s.choose(p.ip, p.key) {
		t.Fatal("stale")
	}
	p.seen = time.Now()
	s.peers[p.ip] = p
	if s.choose(p.ip, "bad") || !s.choose(p.ip, p.key) || s.choose(p.ip, p.key) {
		t.Fatal("wrong peer or multiple sessions")
	}
}
func TestFrame(t *testing.T) {
	for _, f := range []frame{{1, 3, 65535}, {2, -4096, 4096}, {3, 2, 1}, {4, -2400, 0}, {6, 0, 0}} {
		r, err := readFrame(bytes.NewReader(f.bytes()))
		if err != nil || r != f || !f.valid(false) || f.valid(true) {
			t.Fatal(f)
		}
	}
	for _, f := range []frame{{1, 4, 0}, {2, -4097, 0}, {3, 3, 1}, {4, 2401, 0}, {6, 1, 0}, {7, 0, 0}, {8, 0, 0}} {
		if f.valid(false) {
			t.Fatal(f)
		}
	}
}
func event(t *testing.T, s *service, prefix string) string {
	t.Helper()
	select {
	case m := <-s.events:
		if !strings.HasPrefix(m, prefix) {
			t.Fatal(m, "expected", prefix)
		}
		return m
	case <-s.ctx.Done():
		t.Fatal("ended before", prefix)
	case <-time.After(8 * time.Second):
		t.Fatal("timeout", prefix)
	}
	return ""
}
func TestSession(t *testing.T) {
	a, err := identity()
	if err != nil {
		t.Fatal(err)
	}
	b, err := identity()
	if err != nil {
		t.Fatal(err)
	}
	for _, bad := range []bool{false, true} {
		x, y := newService(), newService()
		defer x.cancel()
		defer y.cancel()
		l, r := net.Pipe()
		ap, bp := pin(a.Certificate[0]), pin(b.Certificate[0])
		if bad {
			bp = ap
		}
		go x.session(l, a, peer{key: bp}, true)
		go y.session(r, b, peer{key: ap}, false)
		if bad {
			select {
			case <-x.ctx.Done():
			case <-time.After(8 * time.Second):
				t.Fatal("pin mismatch")
			}
			if len(x.events) > 0 || len(y.events) > 0 {
				t.Fatal("invalid cert reached verification")
			}
			continue
		}
		event(t, x, "verify|send||"+ap[:8]+" · "+bp[:8])
		event(t, y, "verify|receive||"+ap[:8]+" · "+bp[:8])
		select {
		case <-x.events:
			t.Fatal("ready without consent")
		case <-time.After(70 * time.Millisecond):
		}
		y.approved <- struct{}{}
		event(t, x, "ready|send")
		event(t, y, "ready|receive")
		x.out <- frame{1, 1, 32768}
		event(t, y, "frame|1|1|32768")
		x.out <- frame{2, -28, 40}
		event(t, y, "frame|2|-28|40")
		y.out <- frame{7, 0, 0}
		event(t, x, "frame|7|0|0")
		x.cancel()
		select {
		case <-y.ctx.Done():
		case <-time.After(2 * time.Second):
			t.Fatal("disconnect")
		}
	}
}
