//go:build darwin || linux

package main

import "C"

// Calls are serialized on the native UI thread. Each discovery permits at
// most one TLS session. A stale approval can never be reused for a new peer.
var current *service

//export STStart
func STStart() {
	STStop()
	current = newService()
	go current.run()
}

//export STStop
func STStop() {
	if current != nil {
		current.cancel()
		current = nil
	}
}

//export STConnect
func STConnect(ip, key *C.char) C.int {
	if current != nil && current.choose(C.GoString(ip), C.GoString(key)) {
		return 1
	}
	return 0
}

//export STAllow
func STAllow() {
	if current != nil {
		select {
		case current.approved <- struct{}{}:
		default:
		}
	}
}

//export STFrame
func STFrame(k, a, b C.int) {
	if current != nil {
		select {
		case current.out <- frame{int(k), int(a), int(b)}:
		default:
			current.cancel()
		}
	}
}

//export STNext
func STNext() *C.char {
	if current != nil {
		if current.ctx.Err() != nil {
			STStop()
			return C.CString("end")
		}
		select {
		case e := <-current.events:
			return C.CString(e)
		default:
		}
	}
	return nil
}
