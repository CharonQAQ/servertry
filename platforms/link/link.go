// Shared transport for the native desktop clients. No global input hooks.
package main

import (
	"context"
	"crypto/rand"
	"crypto/rsa"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"math/big"
	"net"
	"os"
	"regexp"
	"strings"
	"sync"
	"time"
)

func main() {}

const port = 41731

type frame struct{ k, a, b int }

func (f frame) valid(sender bool) bool {
	k, a, b := f.k, f.a, f.b
	if k == 0 {
		return a == 0 && b == 0
	}
	if sender {
		return k == 7 && a == 0 && b == 0
	}
	switch k {
	case 1:
		return a >= 0 && a < 4 && b >= 0 && b <= 65535
	case 2:
		return a >= -4096 && a <= 4096 && b >= -4096 && b <= 4096
	case 3:
		return a >= 0 && a <= 2 && (b == 0 || b == 1)
	case 4:
		return a >= -2400 && a <= 2400 && b == 0
	case 5:
		return a >= 8 && a <= 254 && (b == 0 || b == 1) // discarded for legacy Windows
	case 6:
		return a == 0 && b == 0
	}
	return false
}
func (f frame) bytes() []byte {
	b := make([]byte, 9)
	b[0] = byte(f.k)
	binary.LittleEndian.PutUint32(b[1:], uint32(f.a))
	binary.LittleEndian.PutUint32(b[5:], uint32(f.b))
	return b
}
func readFrame(r io.Reader) (frame, error) {
	var b [9]byte
	_, err := io.ReadFull(r, b[:])
	return frame{int(b[0]), int(int32(binary.LittleEndian.Uint32(b[1:]))), int(int32(binary.LittleEndian.Uint32(b[5:])))}, err
}
func identity() (tls.Certificate, error) {
	key, err := rsa.GenerateKey(rand.Reader, 2048)
	if err != nil {
		return tls.Certificate{}, err
	}
	cert := &x509.Certificate{SerialNumber: big.NewInt(time.Now().UnixNano()), Subject: pkix.Name{CommonName: "servertry"}, NotBefore: time.Now().Add(-5 * time.Minute), NotAfter: time.Now().Add(24 * time.Hour)}
	der, err := x509.CreateCertificate(rand.Reader, cert, cert, &key.PublicKey, key)
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, err
}
func pin(der []byte) string { return fmt.Sprintf("%X", sha256.Sum256(der)) }
func secure(raw net.Conn, id tls.Certificate, expected string, sender bool) (*tls.Conn, error) {
	// servertry/1 authenticates ephemeral leaf certificates by exact DER pin on
	// both sides. Public CA and hostname checks don't apply to these identities.
	cfg := &tls.Config{Certificates: []tls.Certificate{id}, MinVersion: tls.VersionTLS12, MaxVersion: tls.VersionTLS12,
		SessionTicketsDisabled: true, VerifyConnection: func(state tls.ConnectionState) error {
			if len(state.PeerCertificates) == 0 || pin(state.PeerCertificates[0].Raw) != expected {
				return errors.New("unexpected peer")
			}
			return nil
		}}
	var c *tls.Conn
	if sender {
		cfg.InsecureSkipVerify = true // custom verification above
		cfg.GetClientCertificate = func(*tls.CertificateRequestInfo) (*tls.Certificate, error) { return &id, nil }
		c = tls.Client(raw, cfg)
	} else {
		cfg.ClientAuth = tls.RequireAnyClientCert
		c = tls.Server(raw, cfg)
	}
	raw.SetDeadline(time.Now().Add(6 * time.Second))
	return c, c.Handshake()
}

type peer struct {
	ip, name, key string
	seen          time.Time
}

var beacon = regexp.MustCompile("^servertry/1\\|([A-F0-9]{64})\\|41731\\|([a-zA-Z0-9_?-]{1,63})$")

func parse(data []byte, addr *net.UDPAddr, local *net.IPNet, own string) (peer, bool) {
	if len(data) > 200 || addr.Port != port || !addr.IP.IsPrivate() || !local.Contains(addr.IP) || local.IP.Equal(addr.IP) {
		return peer{}, false
	}
	m := beacon.FindSubmatch(data)
	if m == nil || string(m[1]) == own {
		return peer{}, false
	}
	return peer{addr.IP.String(), string(m[2]), string(m[1]), time.Now()}, true
}
func network() *net.IPNet {
	interfaces, _ := net.Interfaces()
	var best *net.IPNet
	for _, i := range interfaces {
		if i.Flags&(net.FlagUp|net.FlagBroadcast) != net.FlagUp|net.FlagBroadcast || i.Flags&(net.FlagLoopback|net.FlagPointToPoint) != 0 {
			continue
		}
		addrs, _ := i.Addrs()
		for _, a := range addrs {
			n, ok := a.(*net.IPNet)
			if !ok || n.IP.To4() == nil || !n.IP.IsPrivate() {
				continue
			}
			n.IP = n.IP.To4()
			if i.Name == "en0" || strings.HasPrefix(i.Name, "wl") {
				return n
			}
			if best == nil || strings.HasPrefix(i.Name, "en") || strings.HasPrefix(i.Name, "eth") {
				best = n
			}
		}
	}
	return best
}

type service struct {
	ctx      context.Context
	cancel   context.CancelFunc
	events   chan string
	approved chan struct{}
	out      chan frame
	mu       sync.Mutex
	peers    map[string]peer
	busy     bool
	connect  chan peer
}

func newService() *service {
	ctx, cancel := context.WithCancel(context.Background())
	return &service{ctx: ctx, cancel: cancel, events: make(chan string, 512), out: make(chan frame, 384), approved: make(chan struct{}, 1), connect: make(chan peer, 1), peers: map[string]peer{}}
}
func (s *service) emit(e string) {
	select {
	case s.events <- e:
	default:
		s.cancel()
	}
}
func (s *service) choose(ip, key string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	p, ok := s.peers[ip]
	if !ok || s.busy || time.Since(p.seen) >= 9*time.Second || p.key != key {
		return false
	}
	s.busy = true
	s.connect <- p
	return true
}
func (s *service) run() {
	defer s.cancel()
	local := network()
	if local == nil {
		return
	}
	id, err := identity()
	if err != nil || s.ctx.Err() != nil {
		return
	}
	own := pin(id.Certificate[0])
	host, _ := os.Hostname()
	host = regexp.MustCompile("[^a-zA-Z0-9_-]").ReplaceAllString(strings.Split(host, ".")[0], "_")
	packet := []byte("servertry/1|" + own + "|41731|" + host[:min(55, len(host))] + "-Mouse")
	dest := append(net.IP(nil), local.IP...)
	for i := range dest {
		dest[i] |= ^local.Mask[i]
	}
	udp, err := net.ListenUDP("udp4", &net.UDPAddr{Port: port})
	if err != nil {
		return
	}
	defer udp.Close()
	tcp, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: local.IP, Port: port})
	if err != nil {
		return
	}
	defer tcp.Close()
	stop := context.AfterFunc(s.ctx, func() { udp.Close(); tcp.Close() })
	defer stop()
	s.emit("scan|" + local.IP.String())
	go func() {
		for {
			conn, err := tcp.AcceptTCP()
			if err != nil {
				return
			}
			from := conn.RemoteAddr().(*net.TCPAddr).IP.String()
			s.mu.Lock()
			p, ok := s.peers[from]
			accept := ok && !s.busy && time.Since(p.seen) < 9*time.Second
			if accept {
				s.busy = true
			}
			s.mu.Unlock()
			if !accept {
				conn.Close()
				continue
			}
			s.session(conn, id, p, false)
			return
		}
	}()
	buf := make([]byte, 201)
	var next time.Time
	announce := func() error { _, err := udp.WriteToUDP(packet, &net.UDPAddr{IP: dest, Port: port}); return err }
	for s.ctx.Err() == nil {
		select {
		case p := <-s.connect:
			announce()
			d := net.Dialer{LocalAddr: &net.TCPAddr{IP: local.IP}, Timeout: 5500 * time.Millisecond}
			c, err := d.DialContext(s.ctx, "tcp4", net.JoinHostPort(p.ip, "41731"))
			if err != nil {
				return
			}
			s.session(c, id, p, true)
			return
		default:
		}
		if time.Now().After(next) {
			s.mu.Lock()
			busy := s.busy
			for ip, p := range s.peers {
				if time.Since(p.seen) >= 9*time.Second {
					delete(s.peers, ip)
					s.emit("gone|" + ip)
				}
			}
			s.mu.Unlock()
			if !busy && announce() != nil {
				return
			}
			next = time.Now().Add(2 * time.Second)
		}
		udp.SetReadDeadline(time.Now().Add(180 * time.Millisecond))
		n, a, err := udp.ReadFromUDP(buf)
		if err != nil {
			if errors.Is(err, os.ErrDeadlineExceeded) {
				continue
			}
			return
		}
		p, ok := parse(buf[:n], a, local, own)
		if !ok {
			continue
		}
		s.mu.Lock()
		old, found := s.peers[p.ip]
		if !s.busy && (found || len(s.peers) < 64) {
			s.peers[p.ip] = p
			if old.key != p.key || old.name != p.name {
				s.emit("peer|" + p.ip + "|" + p.name + "|" + p.key)
			}
		}
		s.mu.Unlock()
	}
}
func (s *service) session(raw net.Conn, id tls.Certificate, p peer, sender bool) {
	defer s.cancel()
	defer raw.Close()
	stop := context.AfterFunc(s.ctx, func() { raw.Close() })
	defer stop()
	c, err := secure(raw, id, p.key, sender)
	if err != nil {
		return
	}
	first, second := pin(id.Certificate[0])[:8], p.key[:8]
	role := "send"
	if !sender {
		first, second = second, first
		role = "receive"
	}
	s.emit("verify|" + role + "|" + p.name + "|" + first + " · " + second)
	c.SetDeadline(time.Now().Add(36 * time.Second))
	if sender {
		var b [1]byte
		if _, err := io.ReadFull(c, b[:]); err != nil || b[0] != 1 {
			return
		}
	} else {
		select {
		case <-s.ctx.Done():
			return
		case <-time.After(30 * time.Second):
			return
		case <-s.approved:
		}
		if _, err := c.Write([]byte{1}); err != nil {
			return
		}
	}
	s.emit("ready|" + role + "|" + p.name)
	go func() {
		defer s.cancel()
		tick := time.NewTicker(1600 * time.Millisecond)
		defer tick.Stop()
		for {
			var f frame
			select {
			case <-s.ctx.Done():
				return
			case <-tick.C:
			case f = <-s.out:
			}
			if !f.valid(!sender) || f.k == 5 {
				return
			}
			c.SetWriteDeadline(time.Now().Add(5 * time.Second))
			if _, err := c.Write(f.bytes()); err != nil {
				return
			}
		}
	}()
	for s.ctx.Err() == nil {
		c.SetReadDeadline(time.Now().Add(8 * time.Second))
		f, err := readFrame(c)
		if err != nil || !f.valid(sender) {
			return
		}
		if f.k != 0 && f.k != 5 {
			s.emit(fmt.Sprintf("frame|%d|%d|%d", f.k, f.a, f.b))
		}
	}
}
