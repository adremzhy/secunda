import AppKit
import SwiftUI

// Each page prepares its dates and labels once per data change.
// Drawing, hit testing and VoiceOver share the same rectangles.
struct CalendarPage: NSViewRepresentable {
    let mode: CalendarMode
    let first: Date
    let history: History
    let selected: Date?
    let lang: AppLanguage
    let palette: Palette
    let chooseMonth: ((Date) -> Void)?
    let chooseDay: (Date) -> Void

    func makeNSView(context: Context) -> CalendarSurface { CalendarSurface(frame:.zero) }

    func updateNSView(_ view: CalendarSurface, context: Context) {
        view.configure(self)
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: CalendarSurface, context: Context) -> CGSize? {
        proposal.replacingUnspecifiedDimensions()
    }
}

@MainActor
final class CalendarSurface: NSView {
    private struct Entry {
        let month: Int
        let slot: Int?
        let date: Date
        let label: String
        let hint: String
        let enabled: Bool
        let selected: Bool
        let today: Bool
        let ink: NSColor
        let fill: NSColor?
    }

    private var entries: [Entry] = []
    private var monthWeeks: Int?
    private var mode = CalendarMode.month
    private struct ContentKey: Equatable {
        let mode: CalendarMode
        let date: Date
        let history: History
        let selected: Date?
        let lang: AppLanguage
        let light, olive: Bool
    }
    private var lastKey: ContentKey?
    private var layout: CalendarGridLayout { CalendarGridLayout(bounds.size,monthWeeks:monthWeeks,months:mode.months) }
    private struct Key: Hashable {
        let text: String
        let font: NSFont
        let color: NSColor
    }
    private var labels: [Key: (NSAttributedString,CGSize)] = [:]
    private var weekdays: [String] = []
    private var monthBackground = NSColor.clear
    private var accent = NSColor.controlAccentColor
    private var secondary = NSColor.secondaryLabelColor
    private var chooseMonth: ((Date) -> Void)?
    private var chooseDay: ((Date) -> Void)?
    private var pressed: Int?
    private var focus: Int?
    private var elements: [DayElement]?
    private var hovered: Int?
    override var isFlipped: Bool { true }
    override var mouseDownCanMoveWindow: Bool { false }
    override var acceptsFirstResponder: Bool { true }
    override var focusRingType: NSFocusRingType { get { .none } set {} }

    override init(frame: NSRect) {
        super.init(frame:frame)
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        addTrackingArea(NSTrackingArea(rect:.zero,options:[.activeInActiveApp,.mouseMoved,.mouseEnteredAndExited,.inVisibleRect],owner:self))
    }
    required init?(coder:NSCoder) { nil }

    func configure(_ page: CalendarPage) {
        chooseMonth = page.chooseMonth
        chooseDay = page.chooseDay
        let h = page.history, p = page.palette, lang = page.lang
        let key = ContentKey(mode:page.mode,date:page.first,history:h,selected:page.selected,
                             lang:lang,light:p.light,olive:p.olive)
        guard key != lastKey else { return }
        lastKey = key
        mode = page.mode
        monthBackground = NSColor(p.intensity(0).opacity(0.65))
        accent = NSColor(p.accent)
        secondary = NSColor(p.sub)
        weekdays = lang.weekdays
        let normal = NSColor(p.ink)
        let contrast = p.light ? NSColor.white : NSColor(Color(rgb:0x10262b))
        let sessionLabel = lang("Сессии")
        var items: [Entry] = []
        let yearly = mode != .month
        monthWeeks = nil
        items.reserveCapacity(mode.months * 32)
        for month in 0..<mode.months {
            guard let start = h.calendar.date(byAdding:.month,value:month,to:page.first) else { continue }
            let range = ActivityPeriod(.month,containing:start,history:h)
            if yearly {
                let title = lang.date(start,mode == .three ? "LLLL yyyy" : "LLLL").capitalized
                let active = h.calendar.isDate(start,equalTo:page.selected ?? h.today,toGranularity:.month)
                items.append(Entry(month:month,slot:nil,date:start,label:title,hint:title+" · "+lang.units(range.total),
                                   enabled:start <= h.today,selected:false,today:false,ink:active ? accent : normal,fill:nil))
            } else {
                monthWeeks = (range.offset + range.dates.count + 6) / 7
            }
            for (index,date) in range.dates.enumerated() {
                let seconds = h[date], selected = page.selected == date
                let hint = lang.date(date,"d MMMM yyyy")+" · "+lang.units(seconds)+" · "+sessionLabel+" "+String(h.sessionCounts[date,default:0])
                let inverse = selected || seconds >= (p.light ? 7200 : 3600)
                let ink = date > h.today ? secondary.withAlphaComponent(0.55) : inverse ? contrast : normal
                let fill = selected ? accent : seconds > 0 ? NSColor(p.intensity(seconds)) : nil
                items.append(Entry(month:month,slot:range.offset+index,date:date,label:String(index+1),hint:hint,
                                   enabled:date <= h.today,selected:selected,today:date == h.today,ink:ink,fill:fill))
            }
        }
        entries = items
        labels.removeAll(keepingCapacity:true)
        elements = nil
        hovered = nil
        toolTip = nil
        if let focus, !entries.indices.contains(focus) { self.focus = nil }
        needsDisplay = true
    }

    override func setFrameSize(_ newSize: NSSize) {
        let changed = newSize != frame.size
        super.setFrameSize(newSize)
        if changed { needsDisplay = true }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        let layout = self.layout
        let cell = layout.cell
        let pitch = min(cell.width, cell.height)
        let yearly = monthWeeks == nil
        let size = max(1,layout.numbered ? min(yearly ? 30 : 52,pitch-2) : min(15,pitch*0.68))
        let font = min(yearly ? 14 : 20,max(11,floor(pitch/2)))
        let normal = NSFont.systemFont(ofSize:font)
        let bold = NSFont.systemFont(ofSize:font,weight:.semibold)
        let heading = NSFont.systemFont(ofSize:mode == .three && layout.block.width < 174 ? 12 : layout.numbered ? 14 : 12,weight:.semibold)
        let weekday = NSFont.systemFont(ofSize:yearly ? min(10,max(8,floor(cell.width/2))) : 14,weight:.medium)
        let empty = secondary.withAlphaComponent(0.44), future = secondary.withAlphaComponent(0.15)
        func drawText(_ text:String, _ font:NSFont, _ color:NSColor, _ rect:CGRect) {
            let key = Key(text:text,font:font,color:color)
            let label: NSAttributedString
            let measured: CGSize
            if let cached = labels[key] {
                (label,measured) = cached
            } else {
                label = NSAttributedString(string:text,attributes:[.font:font,.foregroundColor:color])
                measured = label.size()
                labels[key] = (label,measured)
            }
            label.draw(at:CGPoint(x:rect.midX-measured.width/2,y:rect.midY-measured.height/2))
        }
        if layout.numbered {
            for tile in 0..<mode.months {
                for (j,day) in weekdays.enumerated() {
                    let r = layout.rect(month:tile,slot:j)
                    let row = CGRect(x:r.minX,y:yearly ? r.minY-14 : 0,width:r.width,height:yearly ? 14 : 20)
                    drawText(day,weekday,secondary,row)
                }
            }
        }
        for (i,item) in entries.enumerated() {
            let rect = layout.rect(month:item.month,slot:item.slot)
            guard dirtyRect.intersects(rect) else { continue }
            if item.slot == nil {
                drawText(item.label,heading,item.ink,rect)
            } else {
                let circle = CGRect(x:rect.midX-size/2,y:rect.midY-size/2,width:size,height:size)
                let base = yearly || !item.enabled ? nil : monthBackground
                if let color = item.fill ?? (layout.numbered ? base : item.enabled ? empty : future) {
                    context.setFillColor(color.cgColor)
                    context.fillEllipse(in:circle)
                }
                if item.today {
                    context.setStrokeColor(accent.cgColor)
                    context.setLineWidth(1.3)
                    context.strokeEllipse(in:circle.insetBy(dx:-0.5,dy:-0.5))
                }
                if layout.numbered { drawText(item.label,item.fill != nil || item.today ? bold : normal,item.ink,rect) }
            }
            if focus == i && window?.firstResponder === self {
                accent.setStroke()
                NSBezierPath(roundedRect:rect.insetBy(dx:0.5,dy:0.5),xRadius:4,yRadius:4).stroke()
            }
        }
    }

    private func index(_ event: NSEvent) -> Int? {
        let point = convert(event.locationInWindow,from:nil)
        let layout = self.layout
        return entries.firstIndex { layout.rect(month:$0.month,slot:$0.slot).contains(point) }
    }
    override func mouseMoved(with event:NSEvent) {
        let i = index(event)
        guard i != hovered else { return }
        hovered = i
        toolTip = i.map { entries[$0].hint }
    }
    override func mouseExited(with event:NSEvent) { hovered = nil; toolTip = nil }
    override func mouseDown(with event:NSEvent) {
        focus = nil
        pressed = index(event)
        needsDisplay = true
    }
    override func mouseUp(with event:NSEvent) {
        defer { pressed = nil }
        if let pressed, pressed == index(event) { _ = activate(pressed) }
    }
    private func activate(_ i:Int) -> Bool {
        guard entries.indices.contains(i),entries[i].enabled else { return false }
        let item = entries[i]
        if item.slot == nil { chooseMonth?(item.date) } else { chooseDay?(item.date) }
        return true
    }

    override func becomeFirstResponder() -> Bool {
        focus = entries.firstIndex(where:{ $0.selected || $0.today }) ?? entries.indices.first
        needsDisplay = true
        return true
    }
    override func resignFirstResponder() -> Bool { focus = nil; needsDisplay = true; return true }
    override func keyDown(with event:NSEvent) {
        guard let i = focus ?? entries.firstIndex(where:{ $0.selected || $0.today }) ?? entries.indices.first
        else { super.keyDown(with:event); return }
        switch event.keyCode {
        case 36,49,76: _ = activate(i)
        case 123,124,125,126:
            let delta = event.keyCode == 123 ? -1 : event.keyCode == 124 ? 1 : event.keyCode == 125 ? 7 : -7
            let next = i + delta
            if entries.indices.contains(next),entries[next].enabled { focus = next; needsDisplay = true }
        default: super.keyDown(with:event)
        }
    }

    private final class DayElement: NSAccessibilityElement {
        weak var owner: CalendarSurface?
        var index = 0
        override func accessibilityPerformPress() -> Bool {
            guard let owner else { return false }
            let i = index
            Task { @MainActor in _ = owner.activate(i) }
            return true
        }
        override func accessibilityFrame() -> NSRect {
            guard let owner, Thread.isMainThread else { return .zero }
            let i = index
            return MainActor.assumeIsolated {
                guard let window = owner.window,owner.entries.indices.contains(i) else { return .zero }
                let item = owner.entries[i]
                let rect = owner.layout.rect(month:item.month,slot:item.slot)
                return window.convertToScreen(owner.convert(rect,to:nil))
            }
        }
    }
    override func accessibilityChildren() -> [Any]? {
        if elements == nil {
            elements = entries.enumerated().map { index,item in
                let element = DayElement()
                element.owner = self
                element.index = index
                element.setAccessibilityParent(self)
                element.setAccessibilityRole(.button)
                element.setAccessibilityLabel(item.hint)
                element.setAccessibilityEnabled(item.enabled)
                element.setAccessibilitySelected(item.selected)
                return element
            }
        }
        return elements
    }
}
