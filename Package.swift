// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "Brim",
    platforms: [.macOS(.v14)],
    targets: [
        // C header describing the private MultitouchSupport touch struct.
        .target(name: "CMultitouch", path: "Sources/CMultitouch"),
        .executableTarget(
            name: "Brim",
            dependencies: ["CMultitouch"],
            path: "Sources/Brim",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("ApplicationServices"),
                .linkedFramework("Carbon"),
                .linkedFramework("ServiceManagement"),
            ]
        ),
    ]
)
