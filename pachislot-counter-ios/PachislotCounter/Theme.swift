import SwiftUI

/// 白黒のドット絵っぽい見た目のための共通設定
enum Pixel {
    static let paper = Color(white: 0.96)
    static let ink = Color.black
    static let gray = Color(white: 0.6)

    static func font(_ size: CGFloat) -> Font {
        .system(size: size, weight: .heavy, design: .monospaced)
    }
}

/// 角ばった枠と、ずれた影つきのボタン
struct PixelButtonStyle: ButtonStyle {
    var inverted = false

    func makeBody(configuration: Configuration) -> some View {
        let dark = inverted != configuration.isPressed
        return configuration.label
            .foregroundColor(dark ? Pixel.paper : Pixel.ink)
            .background(dark ? Pixel.ink : Pixel.paper)
            .overlay(Rectangle().stroke(Pixel.ink, lineWidth: 3))
            .background(Rectangle().fill(Pixel.ink).offset(x: 3, y: 3))
            .offset(x: configuration.isPressed ? 2 : 0, y: configuration.isPressed ? 2 : 0)
    }
}

extension View {
    /// ボタンではない面（パネル）用の枠
    func pixelPanel() -> some View {
        self
            .background(Pixel.paper)
            .overlay(Rectangle().stroke(Pixel.ink, lineWidth: 3))
            .background(Rectangle().fill(Pixel.ink).offset(x: 3, y: 3))
    }
}

// MARK: ドット絵アイコン
// '#' = 黒、'+' = 灰色、'.' = 透明

extension PixelIconKind {
    var bitmap: [String] {
        switch self {
        case .bell:
            return [
                ".....##.....",
                "....#..#....",
                "...#....#...",
                "...#....#...",
                "..#......#..",
                "..#......#..",
                ".#........#.",
                ".#........#.",
                "############",
                "....####....",
            ]
        case .replay:
            return [
                "...######...",
                "..#......##.",
                ".#.....#####",
                ".#......###.",
                "#.........#.",
                "#..........#",
                "#..........#",
                ".#........#.",
                "..#......#..",
                "...######...",
            ]
        case .cherry:
            return [
                ".......##...",
                "......#.#...",
                ".....#...#..",
                "...##.....#.",
                "..#.#.....#.",
                ".####..####.",
                "#++++##++++#",
                "#+#++##+#++#",
                "#++++##++++#",
                ".####..####.",
            ]
        case .watermelon:
            return [
                "############",
                "#++#++#++#+#",
                "#++++++++++#",
                ".#++#++#++#.",
                ".#++++++++#.",
                "..#++++++#..",
                "...######...",
            ]
        case .generic:
            return [
                ".....##.....",
                "....####....",
                "...######...",
                "..########..",
                ".##########.",
                "############",
                ".##########.",
                "..########..",
                "...######...",
                "....####....",
                ".....##.....",
            ]
        }
    }
}

struct PixelIconView: View {
    let kind: PixelIconKind

    var body: some View {
        Canvas { ctx, size in
            let rows = kind.bitmap.map { Array($0) }
            let h = rows.count
            let w = rows.map { $0.count }.max() ?? 1
            let cell = max(1, floor(min(size.width / CGFloat(w), size.height / CGFloat(h))))
            let originX = (size.width - cell * CGFloat(w)) / 2
            let originY = (size.height - cell * CGFloat(h)) / 2
            for (y, row) in rows.enumerated() {
                for (x, ch) in row.enumerated() where ch != "." {
                    let rect = CGRect(x: originX + CGFloat(x) * cell,
                                      y: originY + CGFloat(y) * cell,
                                      width: cell, height: cell)
                    ctx.fill(Path(rect), with: .color(ch == "#" ? Pixel.ink : Pixel.gray))
                }
            }
        }
        .accessibilityHidden(true)
    }
}
