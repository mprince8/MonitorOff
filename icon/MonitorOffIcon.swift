// Draws the MonitorOff app icon and exports every size macOS and Windows need.
// Single source of truth for the artwork — run icon/make-icons.sh to regenerate.
//
//   swiftc -O MonitorOffIcon.swift -o makeicon && ./makeicon <output-dir>
//
// Produces <output-dir>/MonitorOff.iconset/*.png, MonitorOff.ico, and icon-1024.png.

import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

// MARK: - Artwork
//
// Everything is drawn in a 1024×1024 space and scaled to the requested size.
// `inset` controls the padding around the rounded tile: macOS icons sit in a
// 824pt tile inside a 1024pt canvas, Windows icons are near full-bleed.

let canvas: CGFloat = 1024

func rgb(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> CGColor {
    CGColor(colorSpace: CGColorSpaceCreateDeviceRGB(), components: [r, g, b, a])!
}

func roundedRect(_ rect: CGRect, _ radius: CGFloat) -> CGPath {
    CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
}

func drawIcon(into ctx: CGContext, size: CGFloat, inset: CGFloat) {
    ctx.saveGState()
    ctx.scaleBy(x: size / canvas, y: size / canvas)
    ctx.setAllowsAntialiasing(true)

    // At tray/list sizes the monitor body and its stand turn to mush, so below
    // 32px the icon drops to a bare power glyph and uses tighter padding.
    let simplified = size <= 24
    let inset = simplified ? inset * 0.55 : inset

    let tile = CGRect(x: inset, y: inset, width: canvas - inset * 2, height: canvas - inset * 2)
    let tileRadius = tile.width * 0.2237 // macOS "squircle" ratio

    // Tile: graphite-blue gradient, lighter at the top.
    ctx.saveGState()
    ctx.addPath(roundedRect(tile, tileRadius))
    ctx.clip()
    let space = CGColorSpaceCreateDeviceRGB()
    let gradient = CGGradient(colorsSpace: space,
                              colors: [rgb(0.24, 0.29, 0.38), rgb(0.11, 0.14, 0.20),
                                       rgb(0.06, 0.08, 0.12)] as CFArray,
                              locations: [0, 0.55, 1])!
    ctx.drawLinearGradient(gradient,
                           start: CGPoint(x: 0, y: tile.maxY),
                           end: CGPoint(x: 0, y: tile.minY),
                           options: [])
    ctx.restoreGState()

    // Hairline highlight so the tile reads as a raised surface.
    ctx.addPath(roundedRect(tile.insetBy(dx: 3, dy: 3), tileRadius - 3))
    ctx.setStrokeColor(rgb(1, 1, 1, 0.10))
    ctx.setLineWidth(6)
    ctx.strokePath()

    if simplified {
        drawPowerGlyph(into: ctx,
                       center: CGPoint(x: tile.midX, y: tile.midY),
                       radius: tile.width * 0.27,
                       stroke: tile.width * 0.13,
                       color: rgb(0.45, 0.76, 1.0),
                       glow: false)
        ctx.restoreGState()
        return
    }

    // Monitor: white bezel, dark screen, stand below.
    let bezel = CGRect(x: 232, y: 362, width: 560, height: 396)
    let screen = bezel.insetBy(dx: 36, dy: 36)

    ctx.setShadow(offset: CGSize(width: 0, height: -10), blur: 34, color: rgb(0, 0, 0, 0.45))
    ctx.setFillColor(rgb(0.96, 0.97, 0.99))
    ctx.addPath(roundedRect(bezel, 46))
    // Stand neck and base share the bezel's shadow pass.
    ctx.addPath(roundedRect(CGRect(x: 464, y: 316, width: 96, height: 52), 10))
    ctx.addPath(roundedRect(CGRect(x: 380, y: 278, width: 264, height: 42), 20))
    ctx.fillPath()
    ctx.setShadow(offset: .zero, blur: 0, color: nil)

    // Screen glass.
    ctx.saveGState()
    ctx.addPath(roundedRect(screen, 22))
    ctx.clip()
    let glass = CGGradient(colorsSpace: space,
                           colors: [rgb(0.10, 0.13, 0.19), rgb(0.03, 0.04, 0.07)] as CFArray,
                           locations: [0, 1])!
    ctx.drawLinearGradient(glass,
                           start: CGPoint(x: screen.minX, y: screen.maxY),
                           end: CGPoint(x: screen.maxX, y: screen.minY),
                           options: [])
    ctx.restoreGState()

    drawPowerGlyph(into: ctx,
                   center: CGPoint(x: screen.midX, y: screen.midY),
                   radius: 104, stroke: 42,
                   color: rgb(0.34, 0.69, 1.0), glow: true)

    ctx.restoreGState()
}

/// The IEC power symbol: a ring with a gap at the top and a bar through it.
func drawPowerGlyph(into ctx: CGContext, center: CGPoint, radius: CGFloat,
                    stroke: CGFloat, color: CGColor, glow: Bool) {
    ctx.saveGState()
    if glow {
        ctx.setShadow(offset: .zero, blur: 40, color: rgb(0.34, 0.69, 1.0, 0.55))
    }
    ctx.setStrokeColor(color)
    ctx.setLineWidth(stroke)
    ctx.setLineCap(.round)

    let gap: CGFloat = 33 * .pi / 180
    ctx.addArc(center: center, radius: radius,
               startAngle: .pi / 2 + gap, endAngle: .pi / 2 - gap,
               clockwise: false)
    ctx.strokePath()

    ctx.move(to: CGPoint(x: center.x, y: center.y + radius * 0.25))
    ctx.addLine(to: CGPoint(x: center.x, y: center.y + radius + stroke * 0.95))
    ctx.strokePath()
    ctx.restoreGState()
}

// MARK: - Rasterising

func render(size: Int, inset: CGFloat) -> CGImage {
    let ctx = CGContext(data: nil,
                        width: size, height: size,
                        bitsPerComponent: 8, bytesPerRow: size * 4,
                        space: CGColorSpaceCreateDeviceRGB(),
                        bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue
                            | CGBitmapInfo.byteOrder32Little.rawValue)!
    ctx.interpolationQuality = .high
    drawIcon(into: ctx, size: CGFloat(size), inset: inset)
    return ctx.makeImage()!
}

func pngData(_ image: CGImage) -> Data {
    let data = NSMutableData()
    let dest = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(dest, image, nil)
    CGImageDestinationFinalize(dest)
    return data as Data
}

func writePNG(_ image: CGImage, to url: URL) throws {
    try pngData(image).write(to: url)
}

// MARK: - Windows .ico
//
// Entries ≤128px are written as uncompressed DIBs and 256px as PNG. Windows
// accepts PNG at every size, but System.Drawing/NotifyIcon is happiest with
// DIBs for the small ones it actually draws in the tray.

func bgraPixels(_ image: CGImage) -> [UInt8] {
    let w = image.width, h = image.height
    var buf = [UInt8](repeating: 0, count: w * h * 4)
    buf.withUnsafeMutableBytes { raw in
        let ctx = CGContext(data: raw.baseAddress,
                            width: w, height: h,
                            bitsPerComponent: 8, bytesPerRow: w * 4,
                            space: CGColorSpaceCreateDeviceRGB(),
                            bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue
                                | CGBitmapInfo.byteOrder32Little.rawValue)!
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
    }
    // DIBs store straight alpha; undo the premultiplication.
    for i in stride(from: 0, to: buf.count, by: 4) {
        let a = buf[i + 3]
        guard a > 0, a < 255 else { continue }
        for c in 0..<3 {
            buf[i + c] = UInt8(min(255, Int(buf[i + c]) * 255 / Int(a)))
        }
    }
    return buf
}

func dibData(_ image: CGImage) -> Data {
    let w = image.width, h = image.height
    let pixels = bgraPixels(image) // top-down BGRA from CoreGraphics
    var out = Data()

    func u16(_ v: UInt16) { withUnsafeBytes(of: v.littleEndian) { out.append(contentsOf: $0) } }
    func u32(_ v: UInt32) { withUnsafeBytes(of: v.littleEndian) { out.append(contentsOf: $0) } }
    func i32(_ v: Int32) { withUnsafeBytes(of: v.littleEndian) { out.append(contentsOf: $0) } }

    let maskRowBytes = ((w + 31) / 32) * 4
    // BITMAPINFOHEADER — height is doubled to cover the XOR image + AND mask.
    u32(40); i32(Int32(w)); i32(Int32(h * 2)); u16(1); u16(32); u32(0)
    u32(UInt32(w * h * 4 + maskRowBytes * h))
    i32(0); i32(0); u32(0); u32(0)

    // XOR image, bottom-up.
    for row in (0..<h).reversed() {
        out.append(contentsOf: pixels[(row * w * 4)..<((row + 1) * w * 4)])
    }
    // AND mask: fully opaque, the 32-bit alpha channel does the real work.
    out.append(contentsOf: [UInt8](repeating: 0, count: maskRowBytes * h))
    return out
}

func writeICO(sizes: [Int], inset: CGFloat, to url: URL) throws {
    let images = sizes.map { (size: $0, image: render(size: $0, inset: inset)) }
    let blobs = images.map { $0.size >= 256 ? pngData($0.image) : dibData($0.image) }

    var out = Data()
    func u16(_ v: UInt16) { withUnsafeBytes(of: v.littleEndian) { out.append(contentsOf: $0) } }
    func u32(_ v: UInt32) { withUnsafeBytes(of: v.littleEndian) { out.append(contentsOf: $0) } }

    u16(0); u16(1); u16(UInt16(sizes.count)) // ICONDIR

    var offset = 6 + 16 * sizes.count
    for (i, entry) in images.enumerated() {
        let dim = entry.size >= 256 ? 0 : UInt8(entry.size) // 0 means 256
        out.append(dim); out.append(dim); out.append(0); out.append(0)
        u16(1); u16(32)
        u32(UInt32(blobs[i].count))
        u32(UInt32(offset))
        offset += blobs[i].count
    }
    for blob in blobs { out.append(blob) }
    try out.write(to: url)
}

// MARK: - Main

let outDir = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : ".")
let fm = FileManager.default
try fm.createDirectory(at: outDir, withIntermediateDirectories: true)

// macOS: 100pt of padding, per Apple's icon grid.
let macInset: CGFloat = 100
let iconset = outDir.appendingPathComponent("MonitorOff.iconset")
try? fm.removeItem(at: iconset)
try fm.createDirectory(at: iconset, withIntermediateDirectories: true)

for (base, scale) in [(16, 1), (16, 2), (32, 1), (32, 2), (128, 1), (128, 2),
                      (256, 1), (256, 2), (512, 1), (512, 2)] {
    let px = base * scale
    let name = scale == 1 ? "icon_\(base)x\(base).png" : "icon_\(base)x\(base)@2x.png"
    try writePNG(render(size: px, inset: macInset), to: iconset.appendingPathComponent(name))
}

// Windows: near full-bleed, the shell adds its own padding.
try writeICO(sizes: [16, 24, 32, 48, 64, 128, 256], inset: 24,
             to: outDir.appendingPathComponent("MonitorOff.ico"))

// Preview for the README.
try writePNG(render(size: 1024, inset: macInset), to: outDir.appendingPathComponent("icon-1024.png"))

print("Wrote \(iconset.path), MonitorOff.ico and icon-1024.png")
