import AppKit
import SwiftUI
import ServiceManagement

// Arm from the last settings change or dismissal, even when macOS already
// reports a long idle interval. No event tap, keyboard monitoring or sleep assertion.
struct IdleGate {
    var armed = ProcessInfo.processInfo.systemUptime
    func due(now: Double, idle: Double, minutes: Int, enabled: Bool) -> Bool {
        let delay = Double(minutes) * 60
        return enabled && minutes > 0 && idle.isFinite && idle >= delay && now - armed >= delay
    }
}

final class Curtain: NSWindow {
    var dismissAll: (() -> Void)?
    override var canBecomeKey: Bool { true }
    override func sendEvent(_ event: NSEvent) {
        if (event.type == .keyDown && event.keyCode == 53) ||
            (event.type == .leftMouseDown && event.clickCount == 2) {
            dismissAll?()
        } else {
            super.sendEvent(event)
        }
    }
    init(screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        isOpaque = true
        hasShadow = false
        animationBehavior = .none
        backgroundColor = .black
        setFrame(screen.frame, display: false)
    }
}

final class Host: NSObject, ObservableObject, NSApplicationDelegate {
    private let prefs = CommandLine.arguments.contains("--smoke-test") ?
        UserDefaults(suiteName:"io.github.charonqaq.servertry.preview")! : UserDefaults.standard
    private var gate = IdleGate()
    private var panels: [Curtain] = []
    private var timer: Timer?
    private var status: NSStatusItem!
    private var panel: NSWindow!
    private var wasVisible = false
    private var simulation = false
    @Published var displays = [NSScreen]()
    @Published var summary = ""
    @Published var space = ""
    @Published var enabled = false { didSet { prefs.set(enabled, forKey:"automatic"); rearm() } }
    @Published var minutes = 10 { didSet { prefs.set(minutes, forKey:"delay"); rearm() } }
    @Published var paused = false { didSet { rearm() } }
    @Published var login = false
    @Published var loginNote = ""
    @Published var statusText = "手动模式"

    func applicationDidFinishLaunching(_ notification: Notification) {
        simulation = CommandLine.arguments.contains("--smoke-test")
        minutes = min(1440, max(1, prefs.object(forKey:"delay") as? Int ?? 10))
        enabled = prefs.bool(forKey:"automatic")
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.image = NSImage(systemSymbolName:"moon.zzz.fill", accessibilityDescription:"servertry")
        status.button?.toolTip = "servertry"
        status.menu = NSMenu()
        rebuildMenu()
        panel = NSWindow(contentRect:NSRect(x:0,y:0,width:490,height:645),
                         styleMask:[.titled,.closable,.miniaturizable,.resizable],backing:.buffered,defer:false)
        panel.title = "servertry"
        panel.isReleasedWhenClosed = false
        panel.contentView = NSHostingView(rootView: Dashboard(host:self))
        panel.contentMinSize = NSSize(width:390,height:340)
        panel.center()
        NotificationCenter.default.addObserver(self,selector:#selector(closeShare),name:NSWindow.willCloseNotification,object:panel)
        MouseShare.shared.changed = { [weak self] in self?.rearm() }
        NotificationCenter.default.addObserver(self, selector:#selector(changed),
            name:NSApplication.didChangeScreenParametersNotification, object:nil)
        changed()
        refreshLogin()
        sample()
        if simulation {
            if ProcessInfo.processInfo.environment["SERVERTRY_DARK"] == "1" {
                NSApp.appearance = NSAppearance(named:.darkAqua)
                enabled = true
            } else {
                NSApp.appearance = NSAppearance(named:.aqua)
                enabled = false
            }
            checkMouse()
            let gate = IdleGate(armed:10)
            precondition(!gate.due(now:60,idle:99,minutes:1,enabled:true))
            precondition(gate.due(now:70,idle:60,minutes:1,enabled:true))
            precondition(!gate.due(now:71,idle:59,minutes:1,enabled:true))
            precondition(!gate.due(now:71,idle:70,minutes:1,enabled:false))
            panel.contentView?.layoutSubtreeIfNeeded()
            precondition(panel.contentView != nil && status.menu!.items.count >= 4)
            for screen in displays {
                let w = Curtain(screen:screen)
                precondition(w.backgroundColor == .black && w.canBecomeKey)
                w.close()
            }
            panel.orderFrontRegardless()
            DispatchQueue.main.asyncAfter(deadline:.now() + 1) { [self] in
                if let file = ProcessInfo.processInfo.environment["SERVERTRY_PREVIEW"],
                   let view = panel.contentView,
                   let rep = view.bitmapImageRepForCachingDisplay(in:view.bounds) {
                    view.cacheDisplay(in:view.bounds, to:rep)
                    try? rep.representation(using:.png,properties:[:])?.write(to:URL(fileURLWithPath:file))
                }
                cover()
                precondition(panels.count == NSScreen.screens.count && !panels.isEmpty)
                panels.first?.dismissAll?()
                precondition(panels.isEmpty && panel.isVisible)
                print("PASS: native panel, menu, idle gate, curtain construction and restoration")
                NSApp.terminate(nil)
            }
            return
        }
        let loginLaunch = NSAppleEventManager.shared().currentAppleEvent?
            .paramDescriptor(forKeyword: keyAEPropData)?.enumCodeValue == keyAELaunchedAsLogInItem
        if !loginLaunch { show() }
        timer = Timer.scheduledTimer(withTimeInterval:1, repeats:true) { [weak self] _ in self?.tick() }
    }

    @objc func closeShare() { MouseShare.shared.stop() }
    @objc func changed() {
        closeShare()
        if !panels.isEmpty { restore() }
        displays = NSScreen.screens
        rearm()
    }
    func rearm() {
        gate = IdleGate()
        statusText = !enabled ? "手动模式" : paused ? "计时已暂停" : "空闲 \(minutes) 分钟后纯黑"
        if MouseShare.shared.running { statusText = "鼠标共享期间暂停自动纯黑" }
        if status != nil { rebuildMenu() }
    }
    func rebuildMenu() {
        guard let menu = status.menu else { return }
        menu.removeAllItems()
        let sharing = MouseShare.shared.running
        status.button?.image = NSImage(systemSymbolName:sharing ? "computermouse.fill" : "moon.zzz.fill", accessibilityDescription:"servertry")
        func item(_ title:String, _ action:Selector, _ key:String = "") {
            menu.addItem(withTitle:title, action:action, keyEquivalent:key).target = self
        }
        if sharing { item("停止鼠标共享", #selector(closeShare)) }
        item("打开主机面板", #selector(show), ",")
        item(panels.isEmpty ? "立即纯黑" : "恢复画面", #selector(toggleBlack))
        if enabled { item(paused ? "恢复计时" : "暂停计时", #selector(togglePause)) }
        menu.addItem(.separator())
        item("退出 servertry", #selector(quit), "q")
    }
    @objc func togglePause() { paused.toggle() }
    @objc func toggleBlack() {
        if panels.isEmpty { cover() } else { restore() }
    }
    @objc func show() {
        restore()
        refreshLogin()
        sample()
        NSApp.activate(ignoringOtherApps:true)
        panel.makeKeyAndOrderFront(nil)
    }
    func applicationShouldHandleReopen(_ sender:NSApplication, hasVisibleWindows flag:Bool) -> Bool {
        show()
        return true
    }
    @objc func quit() { NSApp.terminate(nil) }
    func applicationWillTerminate(_ notification: Notification) {
        closeShare()
        timer?.invalidate()
        wasVisible = false
        restore()
    }
    func refreshLogin() {
        let state = SMAppService.mainApp.status
        login = state == .enabled || state == .requiresApproval
        loginNote = state == .requiresApproval ? "请在系统设置的登录项中允许启动。" : ""
    }
    func changeLogin(_ value:Bool) {
        do {
            if value { try SMAppService.mainApp.register() }
            else { try SMAppService.mainApp.unregister() }
            refreshLogin()
        } catch {
            refreshLogin()
            loginNote = error.localizedDescription
        }
    }
    func cover() {
        closeShare()
        guard panels.isEmpty, !NSScreen.screens.isEmpty else { return }
        wasVisible = panel.isVisible && !panel.isMiniaturized
        panel.orderOut(nil)
        panels = NSScreen.screens.map { screen in
            let w = Curtain(screen:screen)
            w.dismissAll = { [weak self] in self?.restore() }
            return w
        }
        NSApp.activate(ignoringOtherApps:true)
        for w in panels { w.orderFrontRegardless() }
        panels.first?.makeKeyAndOrderFront(nil)
        NSCursor.hide()
        rebuildMenu()
    }
    func restore() {
        guard !panels.isEmpty else { return }
        let old = panels
        panels.removeAll()
        NSCursor.unhide()
        old.forEach { $0.close() }
        if wasVisible { panel.makeKeyAndOrderFront(nil) }
        rearm()
    }
    private var nextSample:Double = 0
    private func tick() {
        guard panels.isEmpty else { return }
        let now = ProcessInfo.processInfo.systemUptime
        if panel.isVisible && now >= nextSample { sample() }
        guard enabled && !paused && !MouseShare.shared.running else { return }
        let events: [CGEventType] = [.keyDown,.keyUp,.flagsChanged,.mouseMoved,.leftMouseDown,
            .rightMouseDown,.otherMouseDown,.scrollWheel,.leftMouseDragged,.rightMouseDragged,.otherMouseDragged]
        let idle = events.map { CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType:$0) }.min() ?? 0
        if gate.due(now:now,idle:idle,minutes:minutes,enabled:true) { cover() }
    }
    private func sample() {
        let info = ProcessInfo.processInfo
        let mins = Int(info.systemUptime / 60)
        summary = "\(mins / 60) 小时 \(mins % 60) 分钟"
        nextSample = info.systemUptime + 15
        if let attrs = try? FileManager.default.attributesOfFileSystem(forPath:NSHomeDirectory()),
           let free = attrs[.systemFreeSize] as? NSNumber {
            space = ByteCountFormatter.string(fromByteCount:free.int64Value, countStyle:.file)
        } else { space = "—" }
    }
}

struct Dashboard: View {
    @ObservedObject var host: Host
    var body: some View {
        VStack(spacing:0) {
            HStack(spacing:14) {
                Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:52,height:52)
                VStack(alignment:.leading, spacing:4) {
                    Text("主机概览").font(.title2.bold())
                    Text(host.statusText).foregroundStyle(.secondary).font(.callout)
                }
                Spacer()
                Button(action:host.cover) { Label("立即纯黑", systemImage:"moon.fill") }
                    .controlSize(.large).buttonStyle(.borderedProminent)
            }.padding(20)
            Divider()
            Form {
                Section {
                    Toggle("空闲后自动纯黑", isOn:$host.enabled).toggleStyle(.switch)
                    if host.enabled {
                        HStack {
                            Stepper("等待 \(host.minutes) 分钟",value:$host.minutes,in:1...1440)
                            Menu("预设") {
                                ForEach([1,3,5,10,15,30,60], id:\.self) { n in
                                    Button("\(n) 分钟") { host.minutes = n }
                                }
                            }.fixedSize()
                            Button(host.paused ? "恢复" : "暂停",action:host.togglePause)
                        }
                    }
                    Toggle("登录时启动", isOn:Binding(get:{host.login},set:host.changeLogin)).toggleStyle(.switch)
                    if !host.loginNote.isEmpty { Text(host.loginNote).font(.caption) }
                } header: { Text("屏幕保护") }
                  footer: { Text("按 Esc 或双击左键恢复。纯黑仅遮挡画面，不会锁屏或阻止睡眠。").font(.caption) }
                MouseSection()
                Section("显示器") {
                    ForEach(host.displays.indices, id:\.self) { i in
                        let s = host.displays[i]
                        LabeledContent {
                            Text("\(Int(s.frame.width)) × \(Int(s.frame.height)) pt").monospacedDigit()
                        } label: { Label(s.localizedName,systemImage:i == 0 ? "display" : "rectangle.on.rectangle") }
                    }
                }
                Section("主机状态") {
                    LabeledContent("开机运行时间", value:host.summary)
                    LabeledContent("磁盘可用空间", value:host.space)
                }
            }.formStyle(.grouped)
            Divider()
            HStack {
                Text("servertry  " + (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""))
                    .font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("退出",action:host.quit)
            }.padding(.horizontal,20).padding(.vertical,12)
        }.frame(minWidth:390,idealWidth:490,minHeight:340,idealHeight:645)
         .background(Color(nsColor:.windowBackgroundColor))
    }
}

let app = NSApplication.shared
let delegate = Host()
app.setActivationPolicy(.accessory)
app.delegate = delegate
app.run()
