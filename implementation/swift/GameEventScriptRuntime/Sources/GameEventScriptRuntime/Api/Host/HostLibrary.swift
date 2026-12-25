// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The standard host library (specs/Language.md#standard-host-library): the extension functions `:host.storage()` with its
/// result type `:HostStorage` and `:host.now()`, which let scripts read what their host holds and the time of its wall clock.
///
/// A host that offers it passes ``catalog(next:)`` to the compiler and ``extensions(next:)`` to the host, each in front of
/// its own catalog or registry. The namespace `host` belongs to GES: without the library a call of it is a compile error,
/// and the library never hands a `host` call to the registry behind it.
///
/// `:host.storage()` returns `:HostStorage(free: f, bytes: b, limit: l)` as exact integer logical bytes, declared as Number fields, of the host's own storage
/// (specs/HostRuntime.md#storage), read once per call: `bytes` is what it holds, `limit` the storage limit and `free` is
/// `limit - bytes`, never below 0. Without a limit, `limit` and `free` are `nothing`. Entries of native sources are not the
/// host's storage and do not count.
///
/// `:host.now()` returns an `:Instant` of the host's wall clock (``GesHostBuilder/withWallClock(_:)``), which the host reads once
/// per logical message, at the first call, so that every handler of the message and every call in it sees the same instant
/// (specs/HostRuntime.md#wall-clock). A reading outside the years 0001 to 9999 is `nothing`.
public enum GesHostLibrary {
    /// The extension namespace of the functions. It and every namespace below it, such as `host.time`, belong to GES.
    public static let namespace = "host"

    nonisolated(unsafe) static let storageDefinition = try! GesExternalTypeDefinition(
        name: "HostStorage",
        fields: [
            try! GesExternalTypeFieldDefinition(name: "free", kind: .float), try! GesExternalTypeFieldDefinition(name: "bytes", kind: .float),
            try! GesExternalTypeFieldDefinition(name: "limit", kind: .float),
        ],
        constructors: []
    )

    /// The declaration of `:HostStorage`.
    public static var types: [GesExternalTypeDefinition] { [storageDefinition] }

    /// Creates the compiler catalog of the library in front of another one, which resolves every other type.
    public static func catalog(next: (any GesExternalTypeCatalog)? = nil) -> any GesExternalTypeCatalog { CatalogOverlay(next: next) }

    /// Creates the host registry of the library's functions in front of another one, which resolves every other extension.
    public static func extensions(next: (any GesExtensionRegistry)? = nil) -> any GesExtensionRegistry { ExtensionOverlay(next: next) }

    /// Whether a compiler catalog offers the library, so that scripts may call `:host`: it resolves `:HostStorage` to the
    /// library's declaration. Definitions are values in Swift, so the declaration is compared field by field.
    @_spi(Compiler)
    public static func isOffered(_ catalog: any GesExternalTypeCatalog) -> Bool {
        guard let resolved = try? catalog.resolve("HostStorage") else { return false }
        return resolved.name == storageDefinition.name && resolved.constructors.isEmpty
            && resolved.fields.map(\.name) == storageDefinition.fields.map(\.name) && resolved.fields.map(\.kind) == storageDefinition.fields.map(\.kind)
    }

    /// Whether an extension namespace belongs to GES: `host` and every one below it.
    @_spi(Compiler)
    public static func owns(_ extensionName: String) -> Bool { extensionName == namespace || extensionName.hasPrefix(namespace + ".") }

    /// Whether the library has a function of this namespace, name and argument count.
    @_spi(Compiler)
    public static func hasFunction(_ extensionName: String, _ name: String, _ argumentCount: Int) -> Bool { extensionName == namespace && (name == "storage" || name == "now") && argumentCount == 0 }

    private struct CatalogOverlay: GesExternalTypeCatalog {
        let next: (any GesExternalTypeCatalog)?

        var types: [GesExternalTypeDefinition] { [storageDefinition] + (next?.types ?? []).filter { $0.name != "HostStorage" } }

        func resolve(_ typeName: String) throws -> GesExternalTypeDefinition? { typeName == "HostStorage" ? storageDefinition : try next?.resolve(typeName) }
    }

    private struct ExtensionOverlay: GesExtensionRegistry {
        let next: (any GesExtensionRegistry)?

        // Those of the registry behind it outside the namespaces of GES, which it is never asked for.
        var references: [GesExtensionReference]? {
            guard let next else { return [] }
            return next.references?.filter { !owns($0.extensionName) }
        }

        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? {
            if !owns(reference.extensionName) { return try next?.resolve(reference) }
            switch reference.signatureID {
            case "host.storage()": return StorageFunction()
            case "host.now()": return NowFunction()
            default: return nil
            }
        }
    }

    private struct StorageFunction: GesExtensionFunction {
        func invoke(_ call: GesExtensionCall) throws {
            let storage = call.context.storage
            call.setValue(.external(StorageValue(bytes: storage.bytes, limit: storage.limit)))
        }
    }

    private struct NowFunction: GesExtensionFunction {
        func invoke(_ call: GesExtensionCall) throws {
            call.setValue(.temporalOrNothing(.instant, call.context.wallMilliseconds))
        }
    }

    // A `:HostStorage` read by one call.
    private final class StorageValue: GesExternalValue {
        let bytes: Int64
        let limit: Int64

        init(bytes: Int64, limit: Int64) {
            self.bytes = bytes
            self.limit = limit
        }

        var definition: GesExternalTypeDefinition { storageDefinition }

        func field(_ name: String) throws -> GesValue? {
            switch name {
            case "bytes": .integer(bytes)
            case "limit": limit > 0 ? .integer(limit) : .nothing
            case "free": limit > 0 ? .integer(max(0, limit - bytes)) : .nothing
            default: nil
            }
        }
    }
}
