import SwiftUI
import AppKit

struct DashboardSplit<Sidebar: View, Chart: View, Dates: View>: View {
    let palette: Palette
    let lang: AppLanguage
    let sidebar: Sidebar
    let chart: Chart
    let dates: Dates
    @AppStorage("sidebarWidth") private var savedWidth = Double(DashboardLayout.initialWidth)
    @AppStorage("chartHeight") private var savedHeight = Double(DashboardLayout.initialHeight)
    @State private var dragWidth: CGFloat?
    @State private var dragHeight: CGFloat?

    var body: some View {
        GeometryReader { geo in
            let layout = DashboardLayout(geo.size)
            let width = (dragWidth ?? savedWidth).limited(to:layout.sidebar)
            let height = (dragHeight ?? savedHeight).limited(to:layout.chart)
            HStack(spacing:0) {
                sidebar.frame(width:width).background(palette.sidebar)
                Rectangle().fill(palette.line).frame(width:1)
                VStack(spacing:0) {
                    chart.frame(height:height)
                    Rectangle().fill(palette.line).frame(height:1)
                    dates.frame(maxHeight:.infinity)
                }
                .padding(.horizontal, min(30,max(16,(geo.size.width-width-432)/2)))
                .overlay(alignment:.top) {
                    SplitHandle(horizontal:false, value:height, range:layout.chart,
                                initial:DashboardLayout.initialHeight, accent:palette.accent,
                                preview:$dragHeight, saved:$savedHeight)
                        .frame(height:11).offset(y:height-5)
                        .help(lang("Высота графика · Двойной щелчок для сброса"))
                }
            }
            .overlay(alignment:.leading) {
                SplitHandle(horizontal:true, value:width, range:layout.sidebar,
                            initial:DashboardLayout.initialWidth, accent:palette.accent,
                            preview:$dragWidth, saved:$savedWidth)
                    .frame(width:11).offset(x:width-5)
                    .help(lang("Ширина панели · Двойной щелчок для сброса"))
            }
        }
    }
}

private extension CGFloat {
    func limited(to limits: ClosedRange<CGFloat>) -> CGFloat {
        Swift.min(limits.upperBound, Swift.max(limits.lowerBound, self))
    }
}

// Use window coordinates so the moving handle never feeds back into the drag.
// AppKit also keeps the resize cursor separate from the draggable window background.
private struct SplitHandle: NSViewRepresentable {
    let horizontal: Bool
    let value: CGFloat
    let range: ClosedRange<CGFloat>
    let initial: CGFloat
    let accent: Color
    @Binding var preview: CGFloat?
    @Binding var saved: Double

    func makeNSView(context: Context) -> HandleView { HandleView(self) }
    func updateNSView(_ view: HandleView, context: Context) { view.handle = self }

    final class HandleView: NSView {
        var handle: SplitHandle
        private var origin: CGFloat?
        private var hovering = false
        init(_ handle: SplitHandle) {
            self.handle = handle
            super.init(frame:.zero)
            addTrackingArea(NSTrackingArea(rect:.zero,options:[.mouseEnteredAndExited,.activeInActiveApp,.inVisibleRect],owner:self))
        }
        required init?(coder: NSCoder) { nil }
        override var mouseDownCanMoveWindow: Bool { false }
        override func resetCursorRects() {
            addCursorRect(bounds,cursor:handle.horizontal ? .resizeLeftRight : .resizeUpDown)
        }
        override func mouseEntered(with event: NSEvent) { hovering = true; needsDisplay = true }
        override func mouseExited(with event: NSEvent) { hovering = false; needsDisplay = true }
        override func draw(_ dirtyRect: NSRect) {
            guard hovering || origin != nil else { return }
            NSColor(handle.accent).withAlphaComponent(0.65).setFill()
            bounds.insetBy(dx:handle.horizontal ? 4.5 : 0,dy:handle.horizontal ? 0 : 4.5).fill()
        }
        private func coordinate(_ event: NSEvent) -> CGFloat {
            handle.horizontal ? event.locationInWindow.x : -event.locationInWindow.y
        }
        override func mouseDown(with event: NSEvent) {
            if event.clickCount == 2 {
                handle.saved = handle.initial
            } else {
                origin = coordinate(event) - handle.value
            }
        }
        override func mouseDragged(with event: NSEvent) {
            guard let origin else { return }
            handle.preview = (coordinate(event) - origin).limited(to:handle.range)
        }
        override func mouseUp(with event: NSEvent) {
            if let origin, handle.preview != nil {
                handle.saved = (coordinate(event) - origin).limited(to:handle.range)
                handle.preview = nil
            }
            origin = nil
            needsDisplay = true
        }
    }
}
