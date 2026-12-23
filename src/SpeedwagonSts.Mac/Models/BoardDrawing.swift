import SwiftUI

struct BoardStroke {
    var points: [CGPoint] = []
    let color: Color
    let width: CGFloat
    let eraser: Bool

    mutating func append(_ position: CGPoint, in size: CGSize) {
        guard size.width > 0, size.height > 0 else { return }
        let point = CGPoint(x: max(0, min(1, position.x / size.width)), y: max(0, min(1, position.y / size.height)))
        if points.last != point { points.append(point) }
    }

    func paint(_ context: inout GraphicsContext, size: CGSize) {
        guard let first = points.first else { return }
        func scale(_ p: CGPoint) -> CGPoint { CGPoint(x: p.x * size.width, y: p.y * size.height) }
        var path = Path()
        path.move(to: scale(first))
        if points.count == 1 {
            let p = scale(first)
            path.addLine(to: CGPoint(x: p.x + 0.01, y: p.y))
        }
        for p in points.dropFirst() { path.addLine(to: scale(p)) }
        context.blendMode = eraser ? .clear : .normal
        context.stroke(path, with: .color(color), style: StrokeStyle(lineWidth: width * size.width / 960,
                                                                  lineCap: .round, lineJoin: .round))
    }
}

struct BoardDrawing {
    private(set) var revision = UUID()
    private var strokes: [BoardStroke] = []
    private var redoStack: [BoardStroke] = []

    var canUndo: Bool { !strokes.isEmpty }
    var canRedo: Bool { !redoStack.isEmpty }
    var visible: ArraySlice<BoardStroke> {
        // An empty stroke is an undoable clear. It never erases the underlying video.
        if let index = strokes.lastIndex(where: { $0.points.isEmpty }) { return strokes[(index + 1)...] }
        return strokes[...]
    }

    mutating func commit(_ stroke: BoardStroke) {
        revision = UUID()
        strokes.append(stroke)
        redoStack.removeAll()
    }
    mutating func undo() { if let last = strokes.popLast() { redoStack.append(last); revision = UUID() } }
    mutating func redo() { if let last = redoStack.popLast() { strokes.append(last); revision = UUID() } }
    mutating func clear() { commit(BoardStroke(color: .clear, width: 0, eraser: false)) }
}
