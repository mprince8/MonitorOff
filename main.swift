import AppKit
import Carbon

// MARK: - Display model

struct Display {
    let id: CGDirectDisplayID
    let name: String
    let isActive: Bool
    let isBuiltin: Bool
}

// MARK: - Display connect/disconnect

final class DisplayController {
    static let shared = DisplayController()

    private var lastKnownNames: [CGDirectDisplayID: String] = [:]
    private let defaults = UserDefaults.standard
    private let disabledKey = "DisabledDisplayIDs"

    private var disabledIDs: Set<CGDirectDisplayID> {
        get {
            let stored = defaults.array(forKey: disabledKey) as? [Int] ?? []
            return Set(stored.map { CGDirectDisplayID($0) })
        }
        set { defaults.set(newValue.map { Int($0) }, forKey: disabledKey) }
    }

    /// All displays macOS knows about, including soft-disconnected ones.
    func onlineDisplays() -> [Display] {
        var count: UInt32 = 0
        var ids = [CGDirectDisplayID](repeating: 0, count: 16)
        CGGetOnlineDisplayList(16, &ids, &count)
        let online = Array(ids.prefix(Int(count)))
        let active = activeIDs()

        // Cache names while displays are active (NSScreen only lists active ones).
        for screen in NSScreen.screens {
            if let n = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber {
                lastKnownNames[CGDirectDisplayID(truncating: n)] = screen.localizedName
            }
        }

        return online.sorted().map { id in
            let builtin = CGDisplayIsBuiltin(id) != 0
            let fallback = builtin ? "Built-in Display" : "Display \(id)"
            return Display(id: id,
                           name: lastKnownNames[id] ?? fallback,
                           isActive: active.contains(id),
                           isBuiltin: builtin)
        }
    }

    func activeIDs() -> Set<CGDirectDisplayID> {
        var count: UInt32 = 0
        var ids = [CGDirectDisplayID](repeating: 0, count: 16)
        CGGetActiveDisplayList(16, &ids, &count)
        return Set(ids.prefix(Int(count)))
    }

    /// Raw private-API call. Session-scoped, so a logout/reboot always restores displays.
    @discardableResult
    private func configure(_ id: CGDirectDisplayID, enabled: Bool) -> Bool {
        var config: CGDisplayConfigRef?
        guard CGBeginDisplayConfiguration(&config) == .success, let config = config else {
            return false
        }
        guard CGSConfigureDisplayEnabled(config, id, enabled) == .success else {
            CGCancelDisplayConfiguration(config)
            return false
        }
        return CGCompleteDisplayConfiguration(config, .forSession) == .success
    }

    func disconnect(_ id: CGDirectDisplayID) {
        // Failsafe: never disconnect the last active display.
        guard activeIDs().count > 1 else {
            NSSound.beep()
            return
        }
        if configure(id, enabled: false) {
            disabledIDs.insert(id)
        } else {
            NSSound.beep()
        }
    }

    func connect(_ id: CGDirectDisplayID) {
        configure(id, enabled: true)
        verifyEnabled([id], attempt: 0)
    }

    func toggle(_ id: CGDirectDisplayID) {
        guard let display = onlineDisplays().first(where: { $0.id == id }) else {
            NSSound.beep()
            return
        }
        display.isActive ? disconnect(id) : connect(id)
    }

    func reconnectAll() {
        var ids = Set(onlineDisplays().filter { !$0.isActive }.map { $0.id })
        ids.formUnion(disabledIDs)
        guard !ids.isEmpty else { return }
        for id in ids { configure(id, enabled: true) }
        verifyEnabled(ids, attempt: 0)
    }

    /// Reconnects can be flaky: verify after a moment, retry, and as a last
    /// resort restore the saved (all-enabled) permanent display configuration.
    private func verifyEnabled(_ ids: Set<CGDirectDisplayID>, attempt: Int) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in
            guard let self = self else { return }
            let active = self.activeIDs()
            let recovered = ids.intersection(active)
            var disabled = self.disabledIDs
            disabled.subtract(recovered)
            self.disabledIDs = disabled

            let still = ids.subtracting(active)
            if still.isEmpty { return }
            if attempt < 2 {
                for id in still { self.configure(id, enabled: true) }
                self.verifyEnabled(still, attempt: attempt + 1)
            } else {
                // Rescue hatch: restore macOS's saved permanent display config.
                CGRestorePermanentDisplayConfiguration()
                self.disabledIDs = []
            }
        }
    }
}

// MARK: - Dimming

/// Built-in panel: real hardware brightness via DisplayServices.
/// External displays: software dimming via gamma tables (works on any monitor).
final class DimController {
    static let shared = DimController()
    private let defaults = UserDefaults.standard
    private let key = "DimLevels"

    private var levels: [String: Float] {
        get { defaults.dictionary(forKey: key) as? [String: Float] ?? [:] }
        set { defaults.set(newValue, forKey: key) }
    }

    func level(for id: CGDirectDisplayID) -> Float {
        if let v = levels[String(id)] { return v }
        if CGDisplayIsBuiltin(id) != 0 {
            var b: Float = 1
            if DisplayServicesGetBrightness(id, &b) == 0 { return b }
        }
        return 1
    }

    func setLevel(_ value: Float, for id: CGDirectDisplayID) {
        var l = levels
        l[String(id)] = value
        levels = l
        apply(to: id)
    }

    func apply(to id: CGDirectDisplayID) {
        let v = max(0.05, min(1, level(for: id)))
        if CGDisplayIsBuiltin(id) != 0, DisplayServicesSetBrightness(id, v) == 0 {
            return
        }
        let g = CGGammaValue(v)
        CGSetDisplayTransferByFormula(id, 0, g, 1, 0, g, 1, 0, g, 1)
    }

    /// Gamma resets whenever the display configuration changes — reapply.
    func reapplyAll() {
        for d in DisplayController.shared.onlineDisplays() where d.isActive {
            if levels[String(d.id)] != nil { apply(to: d.id) }
        }
    }

    func resetAll() {
        levels = [:]
        CGDisplayRestoreColorSyncSettings()
        for d in DisplayController.shared.onlineDisplays() where d.isActive && d.isBuiltin {
            _ = DisplayServicesSetBrightness(d.id, 1)
        }
    }
}

// MARK: - Hotkey model & settings

struct Hotkey: Equatable {
    var keyCode: UInt32
    var modifiers: UInt32 // Carbon modifier mask
}

final class HotkeySettings {
    static let shared = HotkeySettings()
    private let defaults = UserDefaults.standard

    /// Action IDs: 1-6 toggle display N, 0 = reconnect all,
    /// 10 = dim all down, 11 = dim all up.
    static let actionIDs: [UInt32] = [1, 2, 3, 4, 5, 6, 0, 10, 11]

    private static let defaultMods = UInt32(cmdKey | optionKey | controlKey)
    private static let builtinDefaults: [UInt32: Hotkey] = [
        0: Hotkey(keyCode: 0x1D, modifiers: defaultMods),  // 0
        1: Hotkey(keyCode: 0x12, modifiers: defaultMods),  // 1
        2: Hotkey(keyCode: 0x13, modifiers: defaultMods),  // 2
        3: Hotkey(keyCode: 0x14, modifiers: defaultMods),  // 3
        4: Hotkey(keyCode: 0x15, modifiers: defaultMods),  // 4
        5: Hotkey(keyCode: 0x17, modifiers: defaultMods),  // 5
        6: Hotkey(keyCode: 0x16, modifiers: defaultMods),  // 6
        10: Hotkey(keyCode: 0x1B, modifiers: defaultMods), // -
        11: Hotkey(keyCode: 0x18, modifiers: defaultMods), // =
    ]

    func hotkey(for id: UInt32) -> Hotkey? {
        if let stored = defaults.array(forKey: key(id)) as? [Int] {
            guard stored.count == 2 else { return nil } // empty array = cleared
            return Hotkey(keyCode: UInt32(stored[0]), modifiers: UInt32(stored[1]))
        }
        return Self.builtinDefaults[id]
    }

    func set(_ hotkey: Hotkey?, for id: UInt32) {
        if let h = hotkey {
            defaults.set([Int(h.keyCode), Int(h.modifiers)], forKey: key(id))
        } else {
            defaults.set([Int](), forKey: key(id))
        }
    }

    func title(for id: UInt32) -> String {
        switch id {
        case 0: return "Reconnect All Displays"
        case 10: return "Dim All Displays Down"
        case 11: return "Dim All Displays Up"
        default: return "Toggle Display \(id)"
        }
    }

    private func key(_ id: UInt32) -> String { "hotkey.\(id)" }
}

// MARK: - Key names / formatting

let keyNames: [UInt32: String] = [
    0x00: "A", 0x01: "S", 0x02: "D", 0x03: "F", 0x04: "H", 0x05: "G", 0x06: "Z",
    0x07: "X", 0x08: "C", 0x09: "V", 0x0B: "B", 0x0C: "Q", 0x0D: "W", 0x0E: "E",
    0x0F: "R", 0x10: "Y", 0x11: "T", 0x12: "1", 0x13: "2", 0x14: "3", 0x15: "4",
    0x16: "6", 0x17: "5", 0x18: "=", 0x19: "9", 0x1A: "7", 0x1B: "-", 0x1C: "8",
    0x1D: "0", 0x1E: "]", 0x1F: "O", 0x20: "U", 0x21: "[", 0x22: "I", 0x23: "P",
    0x25: "L", 0x26: "J", 0x27: "'", 0x28: "K", 0x29: ";", 0x2A: "\\", 0x2B: ",",
    0x2C: "/", 0x2D: "N", 0x2E: "M", 0x2F: ".", 0x32: "`", 0x24: "↩", 0x30: "⇥",
    0x31: "Space", 0x7A: "F1", 0x78: "F2", 0x63: "F3", 0x76: "F4", 0x60: "F5",
    0x61: "F6", 0x62: "F7", 0x64: "F8", 0x65: "F9", 0x6D: "F10", 0x67: "F11",
    0x6F: "F12", 0x7B: "←", 0x7C: "→", 0x7D: "↓", 0x7E: "↑",
]

let functionKeyCodes: Set<UInt32> = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62,
                                     0x64, 0x65, 0x6D, 0x67, 0x6F]

func describe(_ h: Hotkey) -> String {
    var s = ""
    if h.modifiers & UInt32(controlKey) != 0 { s += "⌃" }
    if h.modifiers & UInt32(optionKey) != 0 { s += "⌥" }
    if h.modifiers & UInt32(shiftKey) != 0 { s += "⇧" }
    if h.modifiers & UInt32(cmdKey) != 0 { s += "⌘" }
    s += keyNames[h.keyCode] ?? "key\(h.keyCode)"
    return s
}

func carbonModifiers(from flags: NSEvent.ModifierFlags) -> UInt32 {
    var mods: UInt32 = 0
    if flags.contains(.command) { mods |= UInt32(cmdKey) }
    if flags.contains(.option) { mods |= UInt32(optionKey) }
    if flags.contains(.control) { mods |= UInt32(controlKey) }
    if flags.contains(.shift) { mods |= UInt32(shiftKey) }
    return mods
}

func nsModifierFlags(fromCarbon mods: UInt32) -> NSEvent.ModifierFlags {
    var flags: NSEvent.ModifierFlags = []
    if mods & UInt32(cmdKey) != 0 { flags.insert(.command) }
    if mods & UInt32(optionKey) != 0 { flags.insert(.option) }
    if mods & UInt32(controlKey) != 0 { flags.insert(.control) }
    if mods & UInt32(shiftKey) != 0 { flags.insert(.shift) }
    return flags
}

// MARK: - Global hotkeys

final class HotkeyManager {
    static let shared = HotkeyManager()
    private var refs: [EventHotKeyRef] = []
    private var handlerInstalled = false
    var handler: ((UInt32) -> Void)?

    func registerAll() {
        unregisterAll()
        installHandlerIfNeeded()
        let signature = OSType(0x4D_4F_46_46) // 'MOFF'
        for id in HotkeySettings.actionIDs {
            guard let h = HotkeySettings.shared.hotkey(for: id) else { continue }
            var ref: EventHotKeyRef?
            let hkID = EventHotKeyID(signature: signature, id: id)
            RegisterEventHotKey(h.keyCode, h.modifiers, hkID,
                                GetApplicationEventTarget(), 0, &ref)
            if let ref = ref { refs.append(ref) }
        }
    }

    func unregisterAll() {
        for ref in refs { UnregisterEventHotKey(ref) }
        refs.removeAll()
    }

    private func installHandlerIfNeeded() {
        guard !handlerInstalled else { return }
        handlerInstalled = true
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard),
                                 eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ -> OSStatus in
            var hkID = EventHotKeyID()
            GetEventParameter(event,
                              EventParamName(kEventParamDirectObject),
                              EventParamType(typeEventHotKeyID),
                              nil,
                              MemoryLayout<EventHotKeyID>.size,
                              nil,
                              &hkID)
            HotkeyManager.shared.handler?(hkID.id)
            return noErr
        }, 1, &spec, nil, nil)
    }
}

// MARK: - Control panel window

final class ControlPanelController: NSObject, NSWindowDelegate {
    static let shared = ControlPanelController()

    private var window: NSWindow?

    func show() {
        if window == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 480, height: 300),
                             styleMask: [.titled, .closable, .miniaturizable],
                             backing: .buffered,
                             defer: false)
            w.title = "MonitorOff"
            w.isReleasedWhenClosed = false
            w.delegate = self
            window = w
        }
        refresh()
        NSApp.activate(ignoringOtherApps: true)
        if isFirstShow {
            window?.center()
            isFirstShow = false
        }
        window?.makeKeyAndOrderFront(nil)
    }

    private var isFirstShow = true

    func refreshIfVisible() {
        guard let window = window, window.isVisible else { return }
        refresh()
    }

    private func refresh() {
        guard let window = window else { return }
        let content = buildContent()
        window.contentView = content
        window.setContentSize(content.fittingSize)
    }

    private func buildContent() -> NSStackView {
        var views: [NSView] = []

        for display in DisplayController.shared.onlineDisplays() {
            views.append(makeRow(for: display))
            views.append(makeSeparator())
        }

        views.append(makeButtonRow())

        let stack = NSStackView(views: views)
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 12
        stack.edgeInsets = NSEdgeInsets(top: 20, left: 20, bottom: 20, right: 20)
        return stack
    }

    private func makeRow(for display: Display) -> NSView {
        let name = NSTextField(labelWithString: display.name)
        name.font = NSFont.boldSystemFont(ofSize: NSFont.systemFontSize)

        let status = NSTextField(labelWithString: display.isActive ? "Connected" : "Disconnected")
        status.font = NSFont.systemFont(ofSize: NSFont.smallSystemFontSize)
        status.textColor = display.isActive ? .systemGreen : .systemRed

        let info = NSStackView(views: [name, status])
        info.orientation = .vertical
        info.alignment = .leading
        info.spacing = 2
        info.widthAnchor.constraint(greaterThanOrEqualToConstant: 150).isActive = true

        let level = DimController.shared.level(for: display.id)

        let percent = NSTextField(labelWithString: "\(Int(level * 100))%")
        percent.font = NSFont.monospacedDigitSystemFont(ofSize: NSFont.smallSystemFontSize,
                                                        weight: .regular)
        percent.widthAnchor.constraint(equalToConstant: 42).isActive = true

        let slider = NSSlider(value: Double(level), minValue: 0.05, maxValue: 1.0,
                              target: self, action: #selector(sliderChanged(_:)))
        slider.tag = Int(display.id)
        slider.isContinuous = true
        slider.isEnabled = display.isActive
        slider.widthAnchor.constraint(greaterThanOrEqualToConstant: 150).isActive = true
        sliderPercentLabels[display.id] = percent

        let button = NSButton(title: display.isActive ? "Disconnect" : "Reconnect",
                              target: self, action: #selector(toggleTapped(_:)))
        button.tag = Int(display.id)
        button.bezelStyle = .rounded
        button.widthAnchor.constraint(greaterThanOrEqualToConstant: 100).isActive = true

        let row = NSStackView(views: [info, slider, percent, button])
        row.orientation = .horizontal
        row.alignment = .centerY
        row.spacing = 12
        return row
    }

    private var sliderPercentLabels: [CGDirectDisplayID: NSTextField] = [:]

    private func makeSeparator() -> NSView {
        let box = NSBox()
        box.boxType = .separator
        box.widthAnchor.constraint(greaterThanOrEqualToConstant: 440).isActive = true
        return box
    }

    private func makeButtonRow() -> NSView {
        let reconnect = NSButton(title: "Reconnect All", target: self,
                                 action: #selector(reconnectAllTapped))
        let sleep = NSButton(title: "Sleep Displays", target: self,
                             action: #selector(sleepTapped))
        let reset = NSButton(title: "Reset Dimming", target: self,
                             action: #selector(resetDimTapped))
        let shortcuts = NSButton(title: "Shortcuts…", target: self,
                                 action: #selector(shortcutsTapped))
        for b in [reconnect, sleep, reset, shortcuts] { b.bezelStyle = .rounded }

        let row = NSStackView(views: [reconnect, sleep, reset, shortcuts])
        row.orientation = .horizontal
        row.spacing = 10
        return row
    }

    // MARK: Actions

    @objc private func sliderChanged(_ sender: NSSlider) {
        let id = CGDirectDisplayID(UInt32(sender.tag))
        DimController.shared.setLevel(Float(sender.doubleValue), for: id)
        sliderPercentLabels[id]?.stringValue = "\(Int(sender.doubleValue * 100))%"
    }

    @objc private func toggleTapped(_ sender: NSButton) {
        let id = CGDirectDisplayID(UInt32(sender.tag))
        DisplayController.shared.toggle(id)
        scheduleRefresh()
    }

    @objc private func reconnectAllTapped() {
        DisplayController.shared.reconnectAll()
        scheduleRefresh()
    }

    @objc private func sleepTapped() {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/pmset")
        task.arguments = ["displaysleepnow"]
        try? task.run()
    }

    @objc private func resetDimTapped() {
        DimController.shared.resetAll()
        refresh()
    }

    @objc private func shortcutsTapped() {
        ShortcutsWindowController.shared.show()
    }

    private func scheduleRefresh() {
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in
            self?.refreshIfVisible()
        }
    }
}

// MARK: - Shortcuts window

final class ShortcutsWindowController: NSObject, NSWindowDelegate {
    static let shared = ShortcutsWindowController()

    private var window: NSWindow?
    private var buttons: [UInt32: NSButton] = [:]
    private var recordingID: UInt32?
    private var monitor: Any?

    func show() {
        if window == nil { buildWindow() }
        refresh()
        NSApp.activate(ignoringOtherApps: true)
        window?.center()
        window?.makeKeyAndOrderFront(nil)
    }

    private func buildWindow() {
        var rows: [[NSView]] = []
        for id in HotkeySettings.actionIDs {
            let label = NSTextField(labelWithString: HotkeySettings.shared.title(for: id))
            let button = NSButton(title: "", target: self, action: #selector(recordTapped(_:)))
            button.tag = Int(id)
            button.bezelStyle = .rounded
            button.widthAnchor.constraint(greaterThanOrEqualToConstant: 140).isActive = true
            buttons[id] = button
            rows.append([label, button])
        }

        let grid = NSGridView(views: rows)
        grid.rowSpacing = 8
        grid.columnSpacing = 16

        let hint = NSTextField(wrappingLabelWithString:
            "Click a shortcut, then press the new key combo.\nEsc cancels · Delete removes the shortcut.")
        hint.font = NSFont.systemFont(ofSize: NSFont.smallSystemFontSize)
        hint.textColor = .secondaryLabelColor

        let stack = NSStackView(views: [grid, hint])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 14
        stack.edgeInsets = NSEdgeInsets(top: 20, left: 20, bottom: 20, right: 20)

        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 420, height: 400),
                         styleMask: [.titled, .closable],
                         backing: .buffered,
                         defer: false)
        w.title = "MonitorOff Shortcuts"
        w.isReleasedWhenClosed = false
        w.delegate = self
        w.contentView = stack
        window = w
    }

    private func refresh() {
        for (id, button) in buttons {
            if recordingID == id {
                button.title = "Type shortcut…"
            } else if let h = HotkeySettings.shared.hotkey(for: id) {
                button.title = describe(h)
            } else {
                button.title = "None"
            }
        }
    }

    @objc private func recordTapped(_ sender: NSButton) {
        let id = UInt32(sender.tag)
        if recordingID == id {
            stopRecording()
            refresh()
            return
        }
        startRecording(for: id)
    }

    private func startRecording(for id: UInt32) {
        stopRecording()
        recordingID = id
        // Suspend global hotkeys so the combo reaches us instead of firing.
        HotkeyManager.shared.unregisterAll()
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            self?.handleKeyDown(event)
            return nil // swallow the event
        }
        refresh()
    }

    private func stopRecording() {
        if let monitor = monitor {
            NSEvent.removeMonitor(monitor)
            self.monitor = nil
        }
        recordingID = nil
        HotkeyManager.shared.registerAll()
    }

    private func handleKeyDown(_ event: NSEvent) {
        guard let id = recordingID else { return }
        let keyCode = UInt32(event.keyCode)

        if keyCode == 0x35 { // Esc: cancel
            stopRecording()
            refresh()
            return
        }
        if keyCode == 0x33 || keyCode == 0x75 { // Delete: clear
            HotkeySettings.shared.set(nil, for: id)
            stopRecording()
            refresh()
            return
        }

        let mods = carbonModifiers(from: event.modifierFlags)
        guard mods != 0 || functionKeyCodes.contains(keyCode) else {
            NSSound.beep() // need at least one modifier (except F-keys)
            return
        }
        HotkeySettings.shared.set(Hotkey(keyCode: keyCode, modifiers: mods), for: id)
        stopRecording()
        refresh()
    }

    func windowWillClose(_ notification: Notification) {
        stopRecording()
    }
}

// MARK: - App

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private var statusItem: NSStatusItem!
    private let statusMenu = NSMenu()
    private let displaysMenu = NSMenu(title: "Displays")

    func applicationDidFinishLaunching(_ notification: Notification) {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = statusItem.button {
            button.image = NSImage(systemSymbolName: "display",
                                   accessibilityDescription: "MonitorOff")
        }
        statusMenu.delegate = self
        statusItem.menu = statusMenu

        // The app runs as a regular Dock app, so it needs a real menu bar.
        buildMainMenu()

        HotkeyManager.shared.handler = { [weak self] id in self?.handleHotkey(id) }
        HotkeyManager.shared.registerAll()

        // Warm the name cache while everything is still connected.
        _ = DisplayController.shared.onlineDisplays()

        // Gamma dims reset when displays reconfigure — reapply, and keep UI fresh.
        NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification,
            object: nil, queue: .main) { _ in
            DimController.shared.reapplyAll()
            ControlPanelController.shared.refreshIfVisible()
        }

        // Launching from the Dock or Finder should show something.
        ControlPanelController.shared.show()
    }

    /// Clicking the Dock icon with no window open reopens the control panel.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { ControlPanelController.shared.show() }
        return true
    }

    /// Closing the control panel leaves the app alive in the menu bar.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    // MARK: Main menu

    private func buildMainMenu() {
        let mainMenu = NSMenu()

        let appItem = NSMenuItem()
        let appMenu = NSMenu(title: "MonitorOff")
        appMenu.addItem(withTitle: "About MonitorOff",
                        action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)),
                        keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Open Control Panel…",
                        action: #selector(openPanel), keyEquivalent: ",")
        appMenu.addItem(withTitle: "Set Shortcuts…",
                        action: #selector(openShortcuts), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Hide MonitorOff",
                        action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        let hideOthers = appMenu.addItem(withTitle: "Hide Others",
                                         action: #selector(NSApplication.hideOtherApplications(_:)),
                                         keyEquivalent: "h")
        hideOthers.keyEquivalentModifierMask = [.command, .option]
        appMenu.addItem(withTitle: "Show All",
                        action: #selector(NSApplication.unhideAllApplications(_:)),
                        keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Quit MonitorOff",
                        action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        mainMenu.addItem(appItem)

        let displaysItem = NSMenuItem()
        displaysMenu.delegate = self
        displaysItem.submenu = displaysMenu
        mainMenu.addItem(displaysItem)

        let windowItem = NSMenuItem()
        let windowMenu = NSMenu(title: "Window")
        windowMenu.addItem(withTitle: "Minimize",
                           action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windowMenu.addItem(withTitle: "Close",
                           action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        windowMenu.addItem(.separator())
        windowMenu.addItem(withTitle: "Bring All to Front",
                           action: #selector(NSApplication.arrangeInFront(_:)), keyEquivalent: "")
        windowItem.submenu = windowMenu
        mainMenu.addItem(windowItem)

        NSApp.mainMenu = mainMenu
        NSApp.windowsMenu = windowMenu
    }

    private func handleHotkey(_ id: UInt32) {
        switch id {
        case 0:
            DisplayController.shared.reconnectAll()
        case 10, 11:
            let delta: Float = id == 10 ? -0.1 : 0.1
            for d in DisplayController.shared.onlineDisplays() where d.isActive {
                let v = max(0.05, min(1, DimController.shared.level(for: d.id) + delta))
                DimController.shared.setLevel(v, for: d.id)
            }
            ControlPanelController.shared.refreshIfVisible()
        default:
            let displays = DisplayController.shared.onlineDisplays()
            let index = Int(id) - 1
            guard index >= 0, index < displays.count else {
                NSSound.beep()
                return
            }
            DisplayController.shared.toggle(displays[index].id)
        }
    }

    /// Populates both the menu bar item and the Displays menu in the main menu.
    func menuNeedsUpdate(_ menu: NSMenu) {
        // Only the status item carries the full set. The main menu already has
        // Open Control Panel, Set Shortcuts and Quit in the app menu.
        let isStatusItem = (menu === statusMenu)
        menu.removeAllItems()

        if isStatusItem {
            let panel = NSMenuItem(title: "Open Control Panel…",
                                   action: #selector(openPanel),
                                   keyEquivalent: "")
            panel.target = self
            menu.addItem(panel)
            menu.addItem(.separator())
        }

        let displays = DisplayController.shared.onlineDisplays()
        for (i, display) in displays.enumerated() {
            let title = display.isActive ? display.name : "\(display.name) — disconnected"
            let item = NSMenuItem(title: title,
                                  action: #selector(toggleDisplay(_:)),
                                  keyEquivalent: "")
            // Main-menu key equivalents fire while the app is frontmost, which
            // would double up with the global hotkey. Status menus don't.
            if isStatusItem { applyKeyEquivalent(item, actionID: UInt32(i + 1)) }
            item.target = self
            item.representedObject = NSNumber(value: display.id)
            item.state = display.isActive ? .on : .off
            menu.addItem(item)
        }

        menu.addItem(.separator())

        let reconnect = NSMenuItem(title: "Reconnect All Displays",
                                   action: #selector(reconnectAll),
                                   keyEquivalent: "")
        if isStatusItem { applyKeyEquivalent(reconnect, actionID: 0) }
        reconnect.target = self
        menu.addItem(reconnect)

        guard isStatusItem else { return }

        menu.addItem(.separator())

        let shortcuts = NSMenuItem(title: "Set Shortcuts…",
                                   action: #selector(openShortcuts),
                                   keyEquivalent: "")
        shortcuts.target = self
        menu.addItem(shortcuts)

        menu.addItem(NSMenuItem(title: "Quit MonitorOff",
                                action: #selector(NSApplication.terminate(_:)),
                                keyEquivalent: "q"))
    }

    /// Best-effort: show the configured shortcut next to the menu item.
    private func applyKeyEquivalent(_ item: NSMenuItem, actionID: UInt32) {
        guard let h = HotkeySettings.shared.hotkey(for: actionID),
              let name = keyNames[h.keyCode],
              name.count == 1 else { return }
        item.keyEquivalent = name.lowercased()
        item.keyEquivalentModifierMask = nsModifierFlags(fromCarbon: h.modifiers)
    }

    @objc private func openPanel() {
        ControlPanelController.shared.show()
    }

    @objc private func toggleDisplay(_ sender: NSMenuItem) {
        guard let number = sender.representedObject as? NSNumber else { return }
        DisplayController.shared.toggle(CGDirectDisplayID(truncating: number))
    }

    @objc private func reconnectAll() {
        DisplayController.shared.reconnectAll()
    }

    @objc private func openShortcuts() {
        ShortcutsWindowController.shared.show()
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
// .regular puts MonitorOff in the Dock and the app switcher alongside its
// menu bar item. The menu bar item works the same either way.
app.setActivationPolicy(.regular)
app.run()
