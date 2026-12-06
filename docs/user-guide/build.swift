import AppKit
import CoreGraphics
import CoreText
import Foundation

let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
let source = try String(contentsOf: root.appendingPathComponent("docs/user-guide/guide.md"), encoding: .utf8)
let output = root.appendingPathComponent("mobile/budgee_app/web/guide/Budgee-User-Guide.pdf")
let sections = source.components(separatedBy: "\n## ").dropFirst().map { part -> (String, String) in
    let pieces = part.split(separator: "\n", maxSplits: 1, omittingEmptySubsequences: false)
    return (String(pieces[0]), pieces.count > 1 ? String(pieces[1]).trimmingCharacters(in: .whitespacesAndNewlines) : "")
}
let page = CGRect(x: 0, y: 0, width: 595, height: 842)
var box = page
let navy = NSColor(calibratedRed: 38/255, green: 59/255, blue: 56/255, alpha: 1)
let teal = NSColor(calibratedRed: 7/255, green: 87/255, blue: 79/255, alpha: 1)
let red = NSColor(calibratedRed: 164/255, green: 18/255, blue: 12/255, alpha: 1)
for path in ["inter/Inter.ttf", "poppins/Poppins-SemiBold.ttf", "poppins/Poppins-Bold.ttf"] {
    let url = root.appendingPathComponent("mobile/budgee_app/assets/fonts/\(path)")
    CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil)
}
func draw(_ text: String, x: CGFloat, top: CGFloat, width: CGFloat, size: CGFloat, color: NSColor, bold: Bool = false) -> CGFloat {
    let style = NSMutableParagraphStyle(); style.lineSpacing = 5
    let face = bold ? "Poppins-SemiBold" : "Inter"
    let attrs: [NSAttributedString.Key: Any] = [.font: NSFont(name: face, size: size) ?? (bold ? NSFont.boldSystemFont(ofSize: size) : NSFont.systemFont(ofSize: size)), .foregroundColor: color, .paragraphStyle: style]
    let string = NSAttributedString(string: text, attributes: attrs)
    let bounds = string.boundingRect(with: CGSize(width: width, height: 10000), options: [.usesLineFragmentOrigin, .usesFontLeading])
    string.draw(with: CGRect(x: x, y: page.height - top - bounds.height, width: width, height: bounds.height + 2), options: [.usesLineFragmentOrigin, .usesFontLeading])
    return bounds.height
}
func logo(_ name: String, x: CGFloat, y: CGFloat, width: CGFloat, height: CGFloat) {
    if let image = NSImage(contentsOf: root.appendingPathComponent("mobile/budgee_app/assets/brand/\(name)")) {
        image.draw(in: CGRect(x: x, y: y, width: width, height: height))
    }
}
func footer(_ number: Int) {
    _ = draw("Budgee  •  TechCoeur    |    Guide v1.0.0", x: 48, top: 796, width: 400, size: 9, color: teal)
    _ = draw("\(number)", x: 526, top: 796, width: 22, size: 9, color: navy)
}
guard let context = CGContext(output as CFURL, mediaBox: &box, nil) else { fatalError("PDF context unavailable") }
func begin() { context.beginPDFPage(nil); NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false); NSColor.white.setFill(); page.fill() }
func end() { context.endPDFPage() }
begin()
logo("budgee-symbol.png", x: 48, y: 660, width: 88, height: 88)
_ = draw("budgee.", x: 145, top: 94, width: 370, size: 38, color: navy, bold: true)
_ = draw("A little better with every payday.", x: 48, top: 202, width: 490, size: 18, color: teal)
_ = draw("USER GUIDE", x: 48, top: 332, width: 490, size: 33, color: navy, bold: true)
_ = draw("Version 1.0.0   •   Updated 6 December 2026", x: 48, top: 393, width: 490, size: 12, color: navy)
_ = draw("Plan paydays, understand your balances, and keep debt payments on track.", x: 48, top: 446, width: 480, size: 17, color: navy)
logo("TechCoeur.png", x: 48, y: 62, width: 58, height: 58)
_ = draw("Thoughtfully built by TechCoeur", x: 116, top: 727, width: 350, size: 11, color: red)
footer(1); end()
begin()
_ = draw("Contents", x: 48, top: 62, width: 490, size: 28, color: navy, bold: true)
for (i, section) in sections.enumerated() {
    let top = CGFloat(132 + i * 51)
    _ = draw(section.0, x: 58, top: top, width: 425, size: 13, color: teal)
    _ = draw("\(i + 3)", x: 515, top: top, width: 30, size: 12, color: navy)
    context.setDestination("section-\(i)" as CFString, for: CGRect(x: 48, y: page.height - top - 25, width: 500, height: 29))
}
footer(2); end()
for (i, section) in sections.enumerated() {
    begin()
    context.addDestination("section-\(i)" as CFString, at: CGPoint(x: 48, y: 780))
    _ = draw(String(format: "%02d", i + 1), x: 48, top: 60, width: 60, size: 15, color: red, bold: true)
    _ = draw(section.0, x: 48, top: 96, width: 498, size: 26, color: navy, bold: true)
    let paragraphs = section.1.components(separatedBy: "\n").filter { !$0.isEmpty }
    var top: CGFloat = 157
    for paragraph in paragraphs {
        let height = draw(paragraph, x: 48, top: top, width: 495, size: 13, color: navy)
        top += height + 18
    }
    footer(i + 3); end()
}
context.closePDF()
print("Generated \(output.path) (\(sections.count + 2) pages)")
