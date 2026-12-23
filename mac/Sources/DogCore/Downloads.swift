import Foundation

/// Raw values match the Windows SQLite file.
public enum DownloadState: Int, Sendable {
    case inProgress = 0
    case paused = 1
    case completed = 2
    /// Failed, cancelled, or cut short when Dog closed.
    case interrupted = 3

    public var isActive: Bool { self == .inProgress || self == .paused }
}

/// One line of the downloads list, kept in the profile's dog.db.
public struct DownloadRecord: Identifiable, Equatable, Sendable {
    public let id: Int64
    public let url: String
    public var path: String
    /// 0 when the server did not say.
    public var totalBytes: Int64
    public var receivedBytes: Int64
    public var state: DownloadState
    public var error: String?

    public var fileName: String { (path as NSString).lastPathComponent }
    public var fraction: Double? { totalBytes > 0 ? min(1, Double(receivedBytes) / Double(totalBytes)) : nil }
}
