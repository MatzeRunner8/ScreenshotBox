// Windows-Icon für ScreenshotBox: Schere vor einem Auswahl-Ausschnitt, freistehend ohne Kachel oder Rand.
// Jede Größe wird eigens gezeichnet (kleine Größen mit dickeren Linien und Eckwinkeln statt Strichen),
// damit das Motiv auch mit 16 px im Infobereich klar bleibt.
// Aufruf: xcrun swift make_win_icon.swift <Zielordner> [pic]  → icon_16.png … icon_256.png
// „pic“ (ScreenShotBoxPIC): im Ausschnitt liegt ein Foto (Himmel, Sonne, Berge), damit „nur Bilder“ auf einen Blick erkennbar ist.
import AppKit

let out = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "icon"
let pic = CommandLine.arguments.count > 2 && CommandLine.arguments[2] == "pic"
try? FileManager.default.createDirectory(atPath: out, withIntermediateDirectories: true)

let teal = CGColor(srgbRed: 0.05, green: 0.70, blue: 0.66, alpha: 1)
let orange = CGColor(srgbRed: 0.98, green: 0.42, blue: 0.10, alpha: 1)
let orangeDark = CGColor(srgbRed: 0.72, green: 0.25, blue: 0.04, alpha: 1)
let steelLight = CGColor(srgbRed: 0.93, green: 0.95, blue: 0.97, alpha: 1)
let steelDark = CGColor(srgbRed: 0.62, green: 0.67, blue: 0.72, alpha: 1)
let ink = CGColor(srgbRed: 0.13, green: 0.16, blue: 0.20, alpha: 1)

func render(_ size: Int) -> Data {
    let ss = 4 // Überabtastung
    let px = size * ss
    let ctx = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.scaleBy(x: CGFloat(px) / 256, y: CGFloat(px) / 256) // Zeichenfläche 256×256, y nach oben
    ctx.setLineCap(.round); ctx.setLineJoin(.round)
    let small = size <= 32
    // Mindestbreite in Zielpixeln, umgerechnet auf die 256er-Fläche.
    func w(_ units: CGFloat, minPx: CGFloat) -> CGFloat { max(units, minPx * 256 / CGFloat(size)) }

    // Ausschnitt oben rechts: kleine Größen nur Eckwinkel, große gestrichelter Rahmen.
    // Die untere linke Ecke liegt unter der Schere – sie schneidet den Ausschnitt dort aus.
    let frame = CGRect(x: 102, y: 102, width: 144, height: 144)
    if pic {
        // Foto im Ausschnitt: kräftige, flache Farben, die auch mit 16 px noch zu unterscheiden sind.
        let photo = frame
        ctx.saveGState()
        ctx.clip(to: photo)
        ctx.setFillColor(CGColor(srgbRed: 0.33, green: 0.67, blue: 0.98, alpha: 1))
        ctx.fill(photo)
        ctx.setFillColor(CGColor(srgbRed: 1.0, green: 0.80, blue: 0.13, alpha: 1))
        let sun: CGFloat = small ? 26 : 22
        ctx.fillEllipse(in: CGRect(x: photo.maxX - 30 - sun, y: photo.maxY - 30 - sun, width: 2 * sun, height: 2 * sun))
        let hills = CGMutablePath()
        hills.move(to: CGPoint(x: photo.minX, y: photo.minY))
        hills.addLine(to: CGPoint(x: photo.minX, y: photo.minY + 40))
        hills.addLine(to: CGPoint(x: photo.minX + 62, y: photo.minY + 104))
        hills.addLine(to: CGPoint(x: photo.minX + 100, y: photo.minY + 66))
        hills.addLine(to: CGPoint(x: photo.minX + 118, y: photo.minY + 82))
        hills.addLine(to: CGPoint(x: photo.maxX, y: photo.minY + 30))
        hills.addLine(to: CGPoint(x: photo.maxX, y: photo.minY))
        hills.closeSubpath()
        ctx.addPath(hills)
        ctx.setFillColor(CGColor(srgbRed: 0.16, green: 0.62, blue: 0.30, alpha: 1))
        ctx.fillPath()
        ctx.restoreGState()
    }
    ctx.setStrokeColor(teal)
    ctx.setLineWidth(w(14, minPx: size <= 16 ? 1.6 : 2))
    if small {
        let l: CGFloat = size <= 16 ? 42 : 50
        for (cx, cy, dx, dy) in [(frame.minX, frame.maxY, 1.0, -1.0), (frame.maxX, frame.maxY, -1.0, -1.0),
                                 (frame.maxX, frame.minY, -1.0, 1.0)] as [(CGFloat, CGFloat, CGFloat, CGFloat)] {
            ctx.move(to: CGPoint(x: cx, y: cy + dy * l))
            ctx.addLine(to: CGPoint(x: cx, y: cy))
            ctx.addLine(to: CGPoint(x: cx + dx * l, y: cy))
        }
        ctx.strokePath()
    } else {
        ctx.setLineDash(phase: 6, lengths: [24, 17])
        ctx.addRect(frame)
        ctx.strokePath()
        ctx.setLineDash(phase: 0, lengths: [])
    }

    // Schere: Klingen nach oben rechts, Griffe unten links, beide Ringe getrennt.
    ctx.saveGState()
    ctx.translateBy(x: 132, y: 132)
    ctx.rotate(by: -.pi / 4) // lokal zeigen die Klingen nach +y
    let outline = w(4.5, minPx: size <= 16 ? 0.7 : 0.9)
    let bw: CGFloat = size <= 16 ? 38 : (small ? 30 : 23)          // Klingenbreite am Drehpunkt
    let open: CGFloat = size <= 16 ? 0.40 : (small ? 0.30 : 0.26)     // halber Öffnungswinkel

    func blade(_ side: CGFloat) -> CGPath {
        let p = CGMutablePath()
        let t = CGAffineTransform(rotationAngle: side * open)
        p.move(to: CGPoint(x: -side * 4, y: -16), transform: t)
        p.addLine(to: CGPoint(x: side * bw * 0.75, y: 0), transform: t)
        p.addQuadCurve(to: CGPoint(x: side * 2, y: 138), control: CGPoint(x: side * bw * 0.7, y: 86), transform: t)
        p.addLine(to: CGPoint(x: -side * bw * 0.25, y: 20), transform: t)
        p.closeSubpath()
        return p
    }
    let r: CGFloat = small ? 33 : 29
    let ringW = w(small ? 19 : 16, minPx: size <= 16 ? 1.5 : 1.8)
    func handle(_ side: CGFloat) -> (arm: CGPath, ring: CGRect) {
        // Griff liegt gegenüber der Klinge der anderen Seite.
        let t = CGAffineTransform(rotationAngle: side * open)
        let c = CGPoint(x: side * 26, y: -66).applying(t)
        // Steg vom Drehpunkt bis an den Ring, nicht hinein (sonst füllt er das Griffloch).
        let a = CGPoint(x: 0, y: -8).applying(t)
        let len = hypot(c.x - a.x, c.y - a.y)
        let arm = CGMutablePath()
        arm.move(to: a)
        arm.addLine(to: CGPoint(x: c.x - (c.x - a.x) / len * r, y: c.y - (c.y - a.y) / len * r))
        return (arm, CGRect(x: c.x - r, y: c.y - r, width: 2 * r, height: 2 * r))
    }

    // Griffe: dunkler Umriss (für hellen Grund), darauf Orange.
    for (color, extra) in [(orangeDark, 2 * outline), (orange, 0)] as [(CGColor, CGFloat)] {
        for side in [-1.0, 1.0] as [CGFloat] {
            let h = handle(side)
            ctx.setStrokeColor(color)
            ctx.setLineWidth(ringW + extra)
            ctx.addPath(h.arm); ctx.addEllipse(in: h.ring); ctx.strokePath()
        }
    }
    // Klingen: Stahlverlauf mit dunklem Umriss (hebt sich auf hellem und dunklem Grund ab).
    for side in [1.0, -1.0] as [CGFloat] {
        let b = blade(side)
        ctx.addPath(b)
        ctx.setStrokeColor(ink)
        ctx.setLineWidth(outline * 2)
        ctx.strokePath()
        ctx.saveGState()
        ctx.addPath(b); ctx.clip()
        let g = CGGradient(colorsSpace: nil, colors: (size <= 16 ? [steelLight, steelLight] : [steelLight, steelDark]) as CFArray, locations: [0, 1])!
        ctx.drawLinearGradient(g, start: CGPoint(x: -side * 30, y: 0), end: CGPoint(x: side * 40, y: 0),
                               options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        ctx.restoreGState()
    }
    // Schraube im Drehpunkt
    let sr: CGFloat = w(9, minPx: 1.3)
    ctx.setFillColor(ink)
    ctx.fillEllipse(in: CGRect(x: -sr, y: -sr, width: 2 * sr, height: 2 * sr))
    ctx.restoreGState()

    // Auf Zielgröße herunterrechnen.
    let big = ctx.makeImage()!
    let dst = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    dst.interpolationQuality = .high
    dst.draw(big, in: CGRect(x: 0, y: 0, width: size, height: size))
    let rep = NSBitmapImageRep(cgImage: dst.makeImage()!)
    return rep.representation(using: .png, properties: [:])!
}

for s in [16, 20, 24, 32, 40, 48, 64, 128, 256] {
    try! render(s).write(to: URL(fileURLWithPath: "\(out)/icon_\(s).png"))
}
