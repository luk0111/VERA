// Draws VERA's icon, a bug with a V on its back, into src/Vera.Desktop/Assets. Run on a Mac from the repo root: swift tools/make-icon.swift
// The front page has the same drawing (Views/LogoView.axaml).
import AppKit

func color(_ hex: Int) -> NSColor {
    NSColor(srgbRed: CGFloat(hex >> 16) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: 1)
}

func line(_ points: [(CGFloat, CGFloat)], _ width: CGFloat) {
    let path = NSBezierPath()
    path.move(to: NSPoint(x: points[0].0, y: points[0].1))
    points.dropFirst().forEach { path.line(to: NSPoint(x: $0.0, y: $0.1)) }
    path.lineWidth = width
    path.lineCapStyle = .round
    path.lineJoinStyle = .round
    path.stroke()
}

func draw(_ size: Int, margin: CGFloat) -> Data {
    let picture = NSBitmapImageRep(
        bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
        colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: picture)

    // 1024 by 1024, from the top left.
    let whole = NSAffineTransform()
    whole.scaleX(by: CGFloat(size) / 1024, yBy: -CGFloat(size) / 1024)
    whole.translateX(by: 0, yBy: -1024)
    whole.concat()

    let side = 1024 - 2 * margin
    let tile = NSBezierPath(roundedRect: NSRect(x: margin, y: margin, width: side, height: side), xRadius: side * 0.225, yRadius: side * 0.225)
    NSGradient(starting: color(0x1E3058), ending: color(0x0D162B))!.draw(in: tile, angle: 90)

    // The bug is drawn around (512, 488).
    let bug = NSAffineTransform()
    bug.translateX(by: 512, yBy: 512)
    bug.scale(by: side / 1024 * 0.92)
    bug.translateX(by: -512, yBy: -488)
    bug.concat()

    color(0xFCA311).set()
    for mirror in [false, true] {
        let x: (CGFloat) -> CGFloat = { mirror ? 1024 - $0 : $0 }
        line([(x(452), 222), (x(388), 140)], 44)
        line([(x(312), 470), (x(196), 392)], 50)
        line([(x(300), 600), (x(160), 600)], 50)
        line([(x(330), 724), (x(212), 808)], 50)
    }

    let head = NSBezierPath()
    head.appendArc(withCenter: NSPoint(x: 512, y: 318), radius: 112, startAngle: 180, endAngle: 360)
    head.close()
    head.fill()

    let body = NSBezierPath()
    body.move(to: NSPoint(x: 352, y: 354))
    body.line(to: NSPoint(x: 672, y: 354))
    body.curve(to: NSPoint(x: 732, y: 570), controlPoint1: NSPoint(x: 716, y: 420), controlPoint2: NSPoint(x: 732, y: 500))
    body.curve(to: NSPoint(x: 512, y: 836), controlPoint1: NSPoint(x: 732, y: 730), controlPoint2: NSPoint(x: 640, y: 836))
    body.curve(to: NSPoint(x: 292, y: 570), controlPoint1: NSPoint(x: 384, y: 836), controlPoint2: NSPoint(x: 292, y: 730))
    body.curve(to: NSPoint(x: 352, y: 354), controlPoint1: NSPoint(x: 292, y: 500), controlPoint2: NSPoint(x: 308, y: 420))
    body.fill()

    color(0x14213D).set()
    line([(404, 468), (512, 700), (620, 468)], 60)
    return picture.representation(using: .png, properties: [:])!
}

let assets = "src/Vera.Desktop/Assets"

// A Mac's icons have some room around them.
let set = NSTemporaryDirectory() + "vera-\(getpid()).iconset"
try FileManager.default.createDirectory(atPath: set, withIntermediateDirectories: true)
for size in [16, 32, 128, 256, 512] {
    try draw(size, margin: 100).write(to: URL(fileURLWithPath: "\(set)/icon_\(size)x\(size).png"))
    try draw(size * 2, margin: 100).write(to: URL(fileURLWithPath: "\(set)/icon_\(size)x\(size)@2x.png"))
}
let tool = try Process.run(URL(fileURLWithPath: "/usr/bin/iconutil"), arguments: ["-c", "icns", set, "-o", "\(assets)/vera.icns"])
tool.waitUntilExit()
try FileManager.default.removeItem(atPath: set)

// Windows: a list of sizes, then their pictures.
let sizes = [16, 24, 32, 48, 64, 256]
let pictures = sizes.map { draw($0, margin: 20) }
var icon = Data()
func add(_ value: Int, bytes: Int) { (0..<bytes).forEach { icon.append(UInt8(value >> (8 * $0) & 255)) } }
add(0, bytes: 2); add(1, bytes: 2); add(sizes.count, bytes: 2)
var start = 6 + 16 * sizes.count
for (size, picture) in zip(sizes, pictures) {
    add(size % 256, bytes: 1); add(size % 256, bytes: 1); add(0, bytes: 2); add(1, bytes: 2); add(32, bytes: 2)
    add(picture.count, bytes: 4); add(start, bytes: 4)
    start += picture.count
}
pictures.forEach { icon.append($0) }
try icon.write(to: URL(fileURLWithPath: "\(assets)/vera.ico"))
