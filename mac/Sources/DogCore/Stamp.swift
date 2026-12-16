import Foundation

/// A point in time with the precision and range of .NET's DateTimeOffset: 100 ns ticks since
/// 0001-01-01 UTC. The Windows version writes these in its SQLite file and in sync files;
/// keeping ticks (not a Double) makes every timestamp round-trip exactly, so two computers
/// never see a "newer" copy of the same change.
public struct Stamp: Comparable, Hashable, Codable, CustomStringConvertible, Sendable {
    public var ticks: Int64

    public init(ticks: Int64) { self.ticks = ticks }

    /// .NET's default(DateTimeOffset), used for "never changed" (built-in site rules, old rows).
    public static let zero = Stamp(ticks: 0)

    static let unixEpochTicks: Int64 = 621_355_968_000_000_000
    static let ticksPerSecond: Int64 = 10_000_000

    public init(date: Date) {
        ticks = Stamp.unixEpochTicks + Int64((date.timeIntervalSince1970 * Double(Stamp.ticksPerSecond)).rounded())
    }

    public static func now() -> Stamp { Stamp(date: Date()) }

    public var date: Date { Date(timeIntervalSince1970: Double(ticks - Stamp.unixEpochTicks) / Double(Stamp.ticksPerSecond)) }

    public var isZero: Bool { ticks == 0 }

    public func adding(seconds: Double) -> Stamp { Stamp(ticks: ticks + Int64(seconds * Double(Stamp.ticksPerSecond))) }

    public static func < (a: Stamp, b: Stamp) -> Bool { a.ticks < b.ticks }

    public var description: String { iso }

    // MARK: ISO 8601, as .NET writes it ("O" format: 2026-12-16T15:32:22.1234567+00:00)

    /// UTC, seven fraction digits, "+00:00": the same text .NET's "O" format gives for a UTC value.
    public var iso: String {
        let secondsTotal = Stamp.floorDiv(ticks - Stamp.unixEpochTicks, Stamp.ticksPerSecond)
        let fraction = ticks - Stamp.unixEpochTicks - secondsTotal * Stamp.ticksPerSecond
        let days = Stamp.floorDiv(secondsTotal, 86_400)
        let secOfDay = secondsTotal - days * 86_400
        let (y, m, d) = Stamp.civil(fromDays: days)
        func pad(_ v: Int64, _ n: Int) -> String {
            let s = String(v)
            return s.count >= n ? s : String(repeating: "0", count: n - s.count) + s
        }
        return "\(pad(y, 4))-\(pad(m, 2))-\(pad(d, 2))T\(pad(secOfDay / 3600, 2)):\(pad(secOfDay / 60 % 60, 2)):\(pad(secOfDay % 60, 2)).\(pad(fraction, 7))+00:00"
    }

    /// Parses ISO 8601 as written by .NET, JavaScript or Swift: optional fraction (any number of
    /// digits), "Z", "+HH:MM", "-HH:MM" or no zone (taken as UTC). Returns nil for anything else.
    public static func parse(_ text: String) -> Stamp? {
        let c = Array(text.trimmingCharacters(in: .whitespaces).utf8)
        var i = 0
        func digits(_ n: Int) -> Int64? {
            guard i + n <= c.count else { return nil }
            var v: Int64 = 0
            for k in 0..<n {
                let ch = c[i + k]
                guard ch >= 48 && ch <= 57 else { return nil }
                v = v * 10 + Int64(ch - 48)
            }
            i += n
            return v
        }
        func expect(_ ch: UInt8) -> Bool {
            guard i < c.count, c[i] == ch else { return false }
            i += 1
            return true
        }
        guard let y = digits(4), expect(45), let mo = digits(2), expect(45), let d = digits(2) else { return nil }
        guard mo >= 1, mo <= 12, d >= 1, d <= 31 else { return nil }
        var h: Int64 = 0, mi: Int64 = 0, s: Int64 = 0, frac: Int64 = 0
        if i < c.count && (c[i] == 84 || c[i] == 116 || c[i] == 32) { // T, t or space
            i += 1
            guard let hh = digits(2), expect(58), let mm = digits(2) else { return nil }
            h = hh; mi = mm
            if expect(58) {
                guard let ss = digits(2) else { return nil }
                s = ss
                if i < c.count && (c[i] == 46 || c[i] == 44) { // . or ,
                    i += 1
                    var n = 0
                    while i < c.count, c[i] >= 48, c[i] <= 57 {
                        if n < 7 { frac = frac * 10 + Int64(c[i] - 48) }
                        n += 1
                        i += 1
                    }
                    guard n > 0 else { return nil }
                    for _ in min(n, 7)..<7 { frac *= 10 }
                }
            }
        }
        var offset: Int64 = 0
        if i < c.count {
            if c[i] == 90 || c[i] == 122 { // Z
                i += 1
            } else if c[i] == 43 || c[i] == 45 { // + or -
                let sign: Int64 = c[i] == 45 ? -1 : 1
                i += 1
                guard let oh = digits(2) else { return nil }
                _ = expect(58)
                let om = digits(2) ?? 0
                offset = sign * (oh * 3600 + om * 60)
            }
        }
        guard i == c.count, h < 24, mi < 60, s < 61 else { return nil }
        let days = daysFromCivil(y, mo, d)
        let seconds = days * 86_400 + h * 3600 + mi * 60 + s - offset
        return Stamp(ticks: unixEpochTicks + seconds * ticksPerSecond + frac)
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        let text = try c.decode(String.self)
        guard let s = Stamp.parse(text) else {
            throw DecodingError.dataCorruptedError(in: c, debugDescription: "Not an ISO 8601 date: \(text)")
        }
        self = s
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(iso)
    }

    // Howard Hinnant's civil-date algorithms (proleptic Gregorian, any year).
    static func daysFromCivil(_ y0: Int64, _ m: Int64, _ d: Int64) -> Int64 {
        let y = m <= 2 ? y0 - 1 : y0
        let era = (y >= 0 ? y : y - 399) / 400
        let yoe = y - era * 400
        let mp = (m + 9) % 12
        let doy = (153 * mp + 2) / 5 + d - 1
        let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy
        return era * 146_097 + doe - 719_468
    }

    static func civil(fromDays z0: Int64) -> (Int64, Int64, Int64) {
        let z = z0 + 719_468
        let era = (z >= 0 ? z : z - 146_096) / 146_097
        let doe = z - era * 146_097
        let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365
        let y = yoe + era * 400
        let doy = doe - (365 * yoe + yoe / 4 - yoe / 100)
        let mp = (5 * doy + 2) / 153
        let d = doy - (153 * mp + 2) / 5 + 1
        let m = mp < 10 ? mp + 3 : mp - 9
        return (m <= 2 ? y + 1 : y, m, d)
    }

    static func floorDiv(_ a: Int64, _ b: Int64) -> Int64 {
        let q = a / b
        return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q
    }
}
