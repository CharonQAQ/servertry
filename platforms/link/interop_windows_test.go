package main

import (
	"bufio"
	"context"
	"fmt"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"testing"
	"time"
)

func TestWindows(t *testing.T) {
	exe := filepath.Join(t.TempDir(), "interop.exe")
	compiler := filepath.Join(os.Getenv("SystemRoot"), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe")
	if out, err := exec.Command(compiler, "/nologo", "/out:"+exe, filepath.FromSlash("../../src/Nearby.cs"), filepath.FromSlash("testdata/Interop.cs")).CombinedOutput(); err != nil {
		t.Fatal(string(out), err)
	}
	for _, role := range []string{"send", "receive"} {
		t.Run(role, func(t *testing.T) {
			ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
			defer cancel()
			cmd := exec.CommandContext(ctx, exe, role)
			in, _ := cmd.StdinPipe()
			out, _ := cmd.StdoutPipe()
			cmd.Stderr = os.Stderr
			if err := cmd.Start(); err != nil {
				t.Fatal(err)
			}
			var key string
			var port int
			if _, err := fmt.Fscanln(bufio.NewReader(out), &key, &port); err != nil {
				t.Fatal(err)
			}
			id, err := identity()
			if err != nil {
				t.Fatal(err)
			}
			l, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
			if err != nil {
				t.Fatal(err)
			}
			defer l.Close()
			l.SetDeadline(time.Now().Add(6 * time.Second))
			fmt.Fprintln(in, pin(id.Certificate[0]), l.Addr().(*net.TCPAddr).Port)
			var c net.Conn
			sender := role == "receive"
			if sender {
				c, err = net.Dial("tcp4", fmt.Sprintf("127.0.0.1:%d", port))
			} else {
				c, err = l.Accept()
			}
			if err != nil {
				t.Fatal(err)
			}
			s := newService()
			defer s.cancel()
			go s.session(c, id, peer{key: key}, sender)
			event(t, s, "verify|")
			if !sender {
				s.approved <- struct{}{}
			}
			event(t, s, "ready|")
			if sender {
				s.out <- frame{1, 2, 100}
				event(t, s, "frame|7|0|0")
				s.out <- frame{6, 0, 0}
			} else {
				event(t, s, "frame|1|2|100")
				event(t, s, "frame|2|-45|16")
				s.out <- frame{7, 0, 0}
			}
			if err := cmd.Wait(); err != nil {
				t.Fatal(err)
			}
		})
	}
}
