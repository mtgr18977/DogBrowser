import XCTest
@testable import DogCore

final class StampTests: XCTestCase {
    func testParsesWhatDotNetWrites() {
        let s = Stamp.parse("2026-12-16T15:32:22.1234567+00:00")!
        XCTAssertEqual(s.iso, "2026-12-16T15:32:22.1234567+00:00")
        XCTAssertEqual(Stamp.parse("2026-12-16T12:32:22.1234567-03:00"), s)
        XCTAssertEqual(Stamp.parse("2026-12-16T15:32:22.1234567Z"), s)
    }

    func testDefaultDateTimeOffsetIsZero() {
        XCTAssertEqual(Stamp.parse("0001-01-01T00:00:00+00:00"), .zero)
        XCTAssertEqual(Stamp.zero.iso, "0001-01-01T00:00:00.0000000+00:00")
    }

    func testShortFractionsAndNoFraction() {
        XCTAssertEqual(Stamp.parse("2026-01-02T03:04:05.5Z")!.iso, "2026-01-02T03:04:05.5000000+00:00")
        XCTAssertEqual(Stamp.parse("2026-01-02T03:04:05+00:00")!.iso, "2026-01-02T03:04:05.0000000+00:00")
        XCTAssertEqual(Stamp.parse("2026-01-02T03:04:05.123456789Z")!.iso, "2026-01-02T03:04:05.1234567+00:00")
    }

    func testRejectsGarbage() {
        XCTAssertNil(Stamp.parse("ontem"))
        XCTAssertNil(Stamp.parse("2026-13-01T00:00:00Z"))
        XCTAssertNil(Stamp.parse("2026-01-01T00:00:00Zxx"))
    }

    func testDateRoundTrip() {
        let d = Date(timeIntervalSince1970: 1_800_000_000.25)
        XCTAssertEqual(Stamp(date: d).date.timeIntervalSince1970, d.timeIntervalSince1970, accuracy: 1e-6)
        XCTAssertEqual(Stamp(date: Date(timeIntervalSince1970: 0)).iso, "1970-01-01T00:00:00.0000000+00:00")
    }

    func testJsonRoundTripIsExact() throws {
        let s = Stamp.parse("2026-12-16T15:32:22.9999999+00:00")!
        let data = try JSONEncoder().encode([s])
        XCTAssertEqual(try JSONDecoder().decode([Stamp].self, from: data), [s])
    }
}
