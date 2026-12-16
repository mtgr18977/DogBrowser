// swift-tools-version:5.10
// Dog Browser for macOS: a native SwiftUI app on WebKit (WKWebView).
// DogCore holds everything that must behave exactly like the Windows version
// (tree, SQLite schema, sync file, .conf, site rules, ad-block conversion) and is tested.
import PackageDescription

let package = Package(
    name: "DogBrowserMac",
    platforms: [.macOS(.v13)],
    products: [
        .executable(name: "DogBrowser", targets: ["DogBrowser"]),
        .library(name: "DogCore", targets: ["DogCore"]),
    ],
    targets: [
        .target(
            name: "DogCore",
            linkerSettings: [.linkedLibrary("sqlite3")]
        ),
        .executableTarget(
            name: "DogBrowser",
            dependencies: ["DogCore"]
        ),
        .testTarget(
            name: "DogCoreTests",
            dependencies: ["DogCore"]
        ),
    ]
)
