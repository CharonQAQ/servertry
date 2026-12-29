import AppKit
import SwiftUI
import ApplicationServices

private final class MousePad: NSWindow {
    override var canBecomeKey: Bool { true }
    var leave: ((Bool)->Void)?
    var dx:CGFloat = 0, dy:CGFloat = 0, scroll:CGFloat = 0
    override func resignKey() { super.resignKey(); leave?(false) }
    override func sendEvent(_ e:NSEvent) {
        switch e.type {
        case .keyDown:
            if e.keyCode == 53 || e.keyCode == 111 { leave?(e.keyCode == 111) }
        case .mouseMoved,.leftMouseDragged,.rightMouseDragged,.otherMouseDragged:
            dx += e.deltaX; dy += e.deltaY
            let x = Int32(max(-4096,min(4096,dx))), y = Int32(max(-4096,min(4096,dy)))
            dx -= CGFloat(x); dy -= CGFloat(y)
            if x != 0 || y != 0 { STFrame(2,x,y) }
        case .leftMouseDown,.rightMouseDown,.otherMouseDown,.leftMouseUp,.rightMouseUp,.otherMouseUp:
            if e.buttonNumber <= 2 {
                let down = e.type == .leftMouseDown || e.type == .rightMouseDown || e.type == .otherMouseDown
                STFrame(3,Int32(e.buttonNumber),down ? 1 : 0)
            }
        case .scrollWheel:
            scroll += e.scrollingDeltaY / (e.hasPreciseScrollingDeltas ? 12 : 1)
            let lines = Int32(min(20,max(-20,scroll)))
            scroll -= CGFloat(lines)
            if lines != 0 { STFrame(4,120 * lines,0) }
        default: super.sendEvent(e)
        }
    }
}

private struct Pointer {
    var p = CGPoint.zero
    var held = Set<Int>()
    var side:Int?
    var wheel = 0
    var simulation = false
    var lastClick:TimeInterval = 0
    var lastPoint = CGPoint.zero
    var lastButton = -1
    var clickCount:Int64 = 0
    let buttons:[CGMouseButton] = [.left,.right,.center]
    func post(_ type:CGEventType,_ i:Int) {
        guard !simulation, let e = CGEvent(mouseEventSource:nil,mouseType:type,mouseCursorPosition:p,mouseButton:buttons[i]) else { return }
        if type != .mouseMoved { e.setIntegerValueField(.mouseEventClickState,value:clickCount) }
        e.post(tap:.cghidEventTap)
    }
    mutating func release() {
        for i in held { post([.leftMouseUp,.rightMouseUp,.otherMouseUp][i],i) }
        held.removeAll(); side = nil; wheel = 0; lastButton = -1
    }
    mutating func receive(_ k:Int,_ a:Int,_ b:Int) {
        let r = CGDisplayBounds(CGMainDisplayID())
        if k == 1 {
            release(); side = a
            let t = CGFloat(b)/65535
            p = CGPoint(x:a < 2 ? (a == 0 ? r.maxX-13 : r.minX+12) : r.minX+(r.width-1)*t,
                        y:a >= 2 ? (a == 2 ? r.maxY-13 : r.minY+12) : r.minY+(r.height-1)*t)
            post(.mouseMoved,0); return
        }
        guard let edge = side else { return }
        switch k {
        case 2:
            p.x = min(r.maxX-1,max(r.minX,p.x+CGFloat(a)))
            p.y = min(r.maxY-1,max(r.minY,p.y+CGFloat(b)))
            if let i = held.min() { post([.leftMouseDragged,.rightMouseDragged,.otherMouseDragged][i],i) }
            else {
                post(.mouseMoved,0)
                if [p.x >= r.maxX-1 && a>0,p.x <= r.minX && a<0,p.y >= r.maxY-1 && b>0,p.y <= r.minY && b<0][edge] {
                    release(); if !simulation { STFrame(7,0,0) }
                }
            }
        case 3:
            if b == 1 && held.insert(a).inserted {
                let now = ProcessInfo.processInfo.systemUptime
                let nearby = abs(lastPoint.x-p.x) <= 4 && abs(lastPoint.y-p.y) <= 4
                let repeated = nearby && lastButton == a && now-lastClick <= NSEvent.doubleClickInterval
                clickCount = repeated ? clickCount+1 : 1
                lastButton = a; lastPoint = p; lastClick = now
                post([.leftMouseDown,.rightMouseDown,.otherMouseDown][a],a)
            }
            if b == 0 && held.remove(a) != nil { post([.leftMouseUp,.rightMouseUp,.otherMouseUp][a],a) }
        case 4:
            wheel += a
            if abs(wheel) >= 120 {
                if !simulation { CGEvent(scrollWheelEvent2Source:nil,units:.line,wheelCount:1,wheel1:Int32(wheel/120),wheel2:0,wheel3:0)?.post(tap:.cghidEventTap) }
                wheel %= 120
            }
        case 6: release()
        default: break
        }
    }
}

// Exercise the actual pointer state machine without posting input or requesting permissions.
func checkMouse() {
    var mouse = Pointer()
    mouse.simulation = true
    precondition(STNext() == nil)
    for edge in 0..<4 {
        let dx = [24,-24,0,0][edge], dy = [0,0,24,-24][edge]
        mouse.receive(1,edge,32768)
        mouse.receive(3,0,1)
        mouse.receive(2,dx,dy)
        precondition(mouse.side == edge && mouse.held.contains(0))
        mouse.receive(3,0,0)
        mouse.receive(2,dx,dy)
        precondition(mouse.side == nil && mouse.held.isEmpty)
    }
    mouse.receive(1,0,0)
    mouse.receive(3,1,1)
    mouse.receive(6,0,0)
    precondition(mouse.held.isEmpty && mouse.side == nil)
}

struct MousePeer: Identifiable {
    let id:String, name:String, pin:String
}
final class MouseShare: NSObject, ObservableObject {
    static let shared = MouseShare()
    @Published var running = false
    @Published var peers = [MousePeer]()
    @Published var message = "同一局域网 · 每次连接都需对方确认"
    @Published var code = ""
    @Published var incoming = false
    @Published var sending = false
    @Published var side = 1 { didSet { dwell = 0; armed = false } }
    private var receiving = false
    private var remote = ""
    private var timer:Timer?
    private var lastPoll = Date()
    private var pad:MousePad?
    private var pointer = Pointer()
    private var parked = CGPoint.zero
    private var dwell = 0
    private var armed = false
    var changed:(()->Void)?
    override init(){
        super.init()
        for name in [NSWorkspace.willSleepNotification,NSWorkspace.sessionDidResignActiveNotification,NSWorkspace.screensDidSleepNotification] {
            NSWorkspace.shared.notificationCenter.addObserver(self,selector:#selector(interrupt),name:name,object:nil)
        }
        DistributedNotificationCenter.default().addObserver(self,selector:#selector(interrupt),name:NSNotification.Name("com.apple.screenIsLocked"),object:nil)
    }
    @objc func interrupt(_ n:Notification) { DispatchQueue.main.async { self.stop() } }
    func start(){
        guard !running else { return }
        message = "正在查找附近的电脑…"; running = true
        lastPoll = Date()
        STStart(); changed?()
        let t = Timer(timeInterval:0.012,repeats:true) { [weak self] _ in self?.poll() }
        timer = t; RunLoop.main.add(t,forMode:.common)
    }
    func stop(){
        guard running else { return }
        home(); pointer.release(); STStop()
        timer?.invalidate(); timer = nil
        running = false; incoming = false; sending = false; receiving = false
        peers = []; code = ""; remote = ""; armed = false; dwell = 0
        message = "已停止共享"; changed?()
    }
    func connect(_ p:MousePeer){
        if STConnect(p.id,p.pin) == 1 { peers = []; message = "正在连接 " + p.name }
    }
    func allow(){
        guard incoming else { return }
        if !AXIsProcessTrusted() {
            let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String:true] as CFDictionary
            _ = AXIsProcessTrustedWithOptions(options)
            message = "请在系统设置的“辅助功能”允许 servertry，然后再次确认。超时请重新连接。"
            return
        }
        incoming = false; STAllow()
    }
    private func poll(){
        let now = Date()
        guard now.timeIntervalSince(lastPoll) < 8 else { stop(); return }
        lastPoll = now
        if receiving && !AXIsProcessTrusted() { stop(); return }
        for _ in 0..<128 {
            guard let raw = STNext() else { break }
            let f = String(cString:raw).components(separatedBy:"|")
            free(raw)
            switch f[0] {
            case "scan": message = f[1]+" · 请在另一台电脑打开共享"
            case "peer":
                peers.removeAll { $0.id == f[1] }
                peers.append(MousePeer(id:f[1],name:f[2],pin:f[3]))
            case "gone": peers.removeAll { $0.id == f[1] }
            case "verify":
                peers = []; incoming = f[1] == "receive"; remote = f[2]; code = f[3]
                message = incoming ? remote+" 请求控制本机鼠标。请核对两端标识。" : "等待 "+remote+" 确认，请核对两端标识。"
            case "ready":
                code = ""; sending = f[1] == "send"; receiving = !sending
                message = sending ? "已连接 "+remote+" · 在所选边缘稍停即可跨屏" : remote+" 正在控制本机鼠标"
                changed?()
            case "frame":
                if sending { home() }
                else if receiving { pointer.receive(Int(f[1])!,Int(f[2])!,Int(f[3])!) }
            case "end":
                let connected = sending || receiving
                stop()
                message = connected ? "连接已结束" : "连接未完成，请检查本地网络权限、确认超时或端口占用。"
                return
            default: break
            }
        }
        if sending && pad == nil { edge() }
    }
    private func edge(){
        guard let p = CGEvent(source:nil)?.location else { return }
        let r = CGDisplayBounds(CGMainDisplayID())
        guard r.contains(p),[p.x <= r.minX,p.x >= r.maxX-1,p.y <= r.minY,p.y >= r.maxY-1][side],
              NSEvent.pressedMouseButtons == 0 else { armed = true; dwell = 0; return }
        guard armed else { return }
        dwell += 1
        if dwell >= 25 {
            let t = side < 2 ? (p.y-r.minY)/(r.height-1) : (p.x-r.minX)/(r.width-1)
            enter(Int32(min(1,max(0,t))*65535))
        }
    }
    func enter(_ pos:Int32){
        guard sending, pad == nil, let point = CGEvent(source:nil)?.location else { return }
        armed = false; dwell = 0; parked = point
        let w = MousePad(contentRect:NSRect(x:0,y:0,width:360,height:94),styleMask:.borderless,backing:.buffered,defer:false)
        w.isReleasedWhenClosed = false; w.level = .floating; w.acceptsMouseMovedEvents = true
        w.collectionBehavior = [.moveToActiveSpace,.fullScreenAuxiliary]
        w.contentView = NSHostingView(rootView: VStack(spacing:8) {
            Text("正在控制 " + remote).bold().lineLimit(1)
            Text("Esc 返回本机    ·    F12 断开").foregroundStyle(.secondary)
        }.frame(width:360,height:94))
        w.center(); NSApp.activate(ignoringOtherApps:true); w.makeKeyAndOrderFront(nil)
        guard w.isKeyWindow else { w.close(); message = "请从面板手动进入对方桌面"; return }
        let center = CGPoint(x:w.frame.midX,y:CGDisplayBounds(CGMainDisplayID()).height-w.frame.midY)
        guard CGWarpMouseCursorPosition(center) == .success, CGAssociateMouseAndMouseCursorPosition(0) == .success else {
            w.close(); CGWarpMouseCursorPosition(parked); message = "无法控制指针，请检查系统权限"; return
        }
        NSCursor.hide(); pad = w
        w.leave = { [weak self] end in if end { self?.stop() } else { self?.home() } }
        STFrame(1,Int32(side),pos)
    }
    private func home(){
        guard let w = pad else { return }
        pad = nil; w.leave = nil
        CGAssociateMouseAndMouseCursorPosition(1); CGWarpMouseCursorPosition(parked)
        NSCursor.unhide(); w.close(); STFrame(6,0,0)
    }
}

struct MouseSection: View {
    @ObservedObject var share = MouseShare.shared
    var body: some View {
        Section("鼠标共享") {
            HStack {
                Label(share.message,systemImage:"computermouse").fixedSize(horizontal:false,vertical:true)
                Spacer()
                if share.running { Button("停止",action:share.stop) }
                else { Button("发现设备",action:share.start) }
            }
            if !share.code.isEmpty {
                HStack {
                    Text(share.code).monospaced().textSelection(.enabled)
                    Spacer()
                    if share.incoming { Button("允许本次控制",action:share.allow) }
                }
            }
            ForEach(share.peers) { peer in
                HStack {
                    VStack(alignment:.leading) { Text(peer.name); Text(peer.id).foregroundStyle(.secondary).font(.caption) }
                    Spacer()
                    Button("连接") { share.connect(peer) }
                }
            }
            if share.sending {
                Picker("对方位置",selection:$share.side) {
                    Text("左").tag(0); Text("右").tag(1); Text("上").tag(2); Text("下").tag(3)
                }.pickerStyle(.segmented)
                Button("进入对方桌面") { share.enter(32768) }
            }
        }
    }
}
