// Draws the app icon and writes every format from it. Run on macOS from the repo root:
//   swift packaging/make-icons.swift
import AppKit

func color(_ hex: Int) -> CGColor {
    CGColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: 1)
}

/// The icon on a 1024-point canvas, origin bottom left: a sun over two ranges of mountains.
func draw(_ c: CGContext, margin: CGFloat) {
    // macOS icons sit inside a margin; Windows and tray icons fill the square.
    c.translateBy(x: margin, y: margin)
    c.scaleBy(x: (1024 - 2 * margin) / 1024, y: (1024 - 2 * margin) / 1024)
    c.addPath(CGPath(roundedRect: CGRect(x: 0, y: 0, width: 1024, height: 1024), cornerWidth: 228, cornerHeight: 228, transform: nil))
    c.clip()

    let sky = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: [color(0x1F2A63), color(0x8A4F8F), color(0xF59A5C)] as CFArray, locations: [0, 0.55, 1])!
    c.drawLinearGradient(sky, start: CGPoint(x: 0, y: 1024), end: CGPoint(x: 0, y: 250), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])

    c.setFillColor(color(0xFFE08A))
    c.fillEllipse(in: CGRect(x: 560, y: 520, width: 230, height: 230))

    func shape(_ points: [(CGFloat, CGFloat)], _ fill: Int) {
        c.setFillColor(color(fill))
        c.beginPath()
        c.addLines(between: points.map { CGPoint(x: $0.0, y: $0.1) })
        c.closePath()
        c.fillPath()
    }

    shape([(0, 330), (330, 660), (520, 440), (700, 590), (1024, 300), (1024, 0), (0, 0)], 0x3D4A8A)
    shape([(330, 660), (245, 575), (300, 590), (335, 555), (370, 592), (408, 570)], 0xF4F1FF)
    shape([(0, 160), (250, 360), (470, 210), (720, 450), (1024, 190), (1024, 0), (0, 0)], 0x17213F)
}

func png(_ size: Int, margin: CGFloat) -> Data {
    let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
        hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    let context = NSGraphicsContext(bitmapImageRep: bitmap)!.cgContext
    context.scaleBy(x: CGFloat(size) / 1024, y: CGFloat(size) / 1024)
    draw(context, margin: margin)
    return bitmap.representation(using: .png, properties: [:])!
}

func write(_ data: Data, _ path: String) throws { try data.write(to: URL(fileURLWithPath: path)) }

// macOS: an iconset turned into .icns.
let iconset = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).iconset")
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
for size in [16, 32, 128, 256, 512] {
    try write(png(size, margin: 100), iconset.appendingPathComponent("icon_\(size)x\(size).png").path)
    try write(png(size * 2, margin: 100), iconset.appendingPathComponent("icon_\(size)x\(size)@2x.png").path)
}
let iconutil = try Process.run(URL(fileURLWithPath: "/usr/bin/iconutil"), arguments: ["-c", "icns", iconset.path, "-o", "packaging/AppIcon.icns"])
iconutil.waitUntilExit()
guard iconutil.terminationStatus == 0 else { fatalError("iconutil failed") }
try FileManager.default.removeItem(at: iconset)

// Windows: an .ico holding one PNG per size.
let sizes = [16, 24, 32, 48, 64, 128, 256]
let images = sizes.map { png($0, margin: 0) }
func little(_ value: Int, _ bytes: Int) -> Data { Data((0..<bytes).map { UInt8(value >> (8 * $0) & 255) }) }
var ico = little(0, 2) + little(1, 2) + little(sizes.count, 2)
var offset = 6 + 16 * sizes.count
for (size, image) in zip(sizes, images) {
    ico += little(size % 256, 1) + little(size % 256, 1) + little(0, 2) + little(1, 2) + little(32, 2) + little(image.count, 4) + little(offset, 4)
    offset += image.count
}
images.forEach { ico += $0 }
try write(ico, "src/Wallpaper.App/Assets/app.ico")

try write(png(64, margin: 0), "src/Wallpaper.App/Assets/tray.png")
if CommandLine.arguments.count > 1 { try write(png(512, margin: 100), CommandLine.arguments[1]) }
