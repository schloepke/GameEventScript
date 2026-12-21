// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// The TypeScript class of a handle type, shared by wire code and models: an immutable `<Name>Handle` that holds the id, or the
// root and part of a type with a part, and the version where the type has one, as GesSwiftModelHandles. Integer ids and
// parts and revisions are bigints, hash versions Uint8Arrays. Equality and order use the identity only, a Text by Unicode
// scalars. The constructor throws GesApiError for an id or part outside the declared range or length. A type with
// projections also holds the projection a handle reads its state through, which equality ignores like GesHandle does.
enum GesTypeScriptHandles {
    typealias Code = GesSchemaPlanner.Code

    static func handle(_ code: inout Code, _ handles: [GesModelHandle], _ handle: GesModelHandle, _ declare: (String, String) throws(GesGeneratorError) -> Void) throws(GesGeneratorError) {
        let name = GesModelPlanner.handleName(handle.name)
        try declare(name, "the handle type @\(handle.name)")
        let typeName = GesTypeScriptEmitter.quote(handle.name)
        let withPart = handle.hasPart
        // The canonical text of an id of several values, which the handle holds in idText.
        let ids = withPart ? nil : handle.idValues
        let keyed = handle.isKeyed
        let own = !withPart || keyed
        let root = withPart ? handles.first { $0.name == handle.root }! : nil
        let rootName = root.map { GesModelPlanner.handleName($0.name) } ?? ""
        let version = versionType(handle.version)
        let describe =
            switch handle.version {
            case .revision: ", with its revision"
            case .gesHash: ", with its content hash"
            case .sha1: ", with its SHA-1 version"
            case .sha256: ", with its SHA-256 version"
            default: ""
            }
        let key = handle.key
        let keyType = key.isText ? "string" : "bigint"
        let keyName = withPart ? "part" : ids != nil ? "idText" : "id"
        let of = !handle.state.isEmpty ? "an object of `:\(handle.state)` outside the host" : "an object without state outside the host"
        let rooted = !withPart ? "" : keyed ? ", keyed by a `@" + handle.root! + "`" : ", a part of a `@" + handle.root! + "`"
        let projected = !handle.projections.isEmpty
        let keyedVersion = keyed && version != nil
        code.line("/**")
        code.line(" * A handle `@\(handle.name)`: the identity of \(of)\(rooted)\(describe).")
        code.line(" * Equality and order use the identity and ignore the version\(projected ? " and the projection" : "")\(key.isText ? "; a Text compares by Unicode scalars" : "").")
        code.line(" */")
        code.open("export class \(name) {")
        code.line("/** The name of the handle type, without `@`. */")
        code.line("static readonly typeName = \(typeName);")
        if withPart {
            code.line(keyed ? "/** The root, without a version. */" : "/** The root, whose version is the handle's. */")
            code.line("readonly root: \(rootName);")
            code.line(keyed ? "/** The part, which with the root's id names the object. */" : "/** The part of the root's object. */")
            code.line("readonly part: \(keyType);")
            if keyedVersion {
                code.line("/** The version of its own, or undefined for none. */")
                code.line("readonly version: \(version!) | undefined;")
            }
        } else {
            code.line(ids != nil ? "/** The canonical text of the id, which equality, order and the wire use. */" : "/** The id. */")
            code.line("readonly \(keyName): \(keyType);")
            if let version {
                code.line("/** The version, or undefined for none. */")
                code.line("readonly version: \(version) | undefined;")
            }
        }

        if projected {
            let names = handle.projections.map { "`:" + $0 + "`" }.joined(separator: ", ")
            code.line("/** The projection the handle reads its state through, one of \(names) without `:`; empty for the full view. */")
            code.line("readonly projection: string;")
        }

        code.blank()
        if let ids {
            idConstructor(&code, name, ids, version, projected)
        } else {
            code.line("/**")
            code.line(" * Creates a handle.")
            if withPart { code.line(keyed ? " * @param root - The root, whose version the handle drops." : " * @param root - The root, whose version is the handle's.") }
            code.line(" * @param \(keyName) - The \(keyName), \(keyDescription(key)).")
            if version != nil && own { code.line(" * @param version - The version, or undefined for none.") }
            if projected { code.line(" * @param projection - The projection's name without `:`, or empty for the full view.") }
            code.line(" * @throws {@link GesApiError} when the \(keyName) is out of its declared \(key.isText ? "length" : "range")\(projected ? " or the type declares no such projection" : "").")
            code.line(" */")
            var parameters: [String] = []
            if withPart { parameters.append("root: \(rootName)") }
            parameters.append("\(keyName): \(keyType)")
            if let version, own { parameters.append("version: \(version) | undefined = undefined") }
            if projected { parameters.append("projection: string = \"\"") }
            code.open("constructor(\(parameters.joined(separator: ", "))) {")
            let bound = GesTypeScriptEmitter.quote("The \(keyName) of a @\(handle.name) is out of its declared \(key.isText ? "length" : "range").")
            code.line(
                key.isText
                    ? "if (GesWireRules.utf8Length(\(keyName)) > \(number(key.maxLength))) throw new GesApiError(\(bound));"
                    : "if (\(keyName) < \(number(key.minimum))n || \(keyName) > \(number(key.maximum))n) throw new GesApiError(\(bound));"
            )
            if projected { code.line("if (projection !== \"\" && !\(name).__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @\(handle.name).\");") }
            if withPart { code.line(keyed && root!.version != .none ? "this.root = root.withoutVersion();" : "this.root = root;") }
            code.line("this.\(keyName) = \(keyName);")
            if version != nil && own { code.line("this.version = version;") }
            if projected { code.line("this.projection = projection;") }
            code.close()
        }

        if let ids { idMembers(&code, name, handle, ids, version, projected) }
        if withPart && !keyed, let version {
            code.blank()
            code.line("/** The version: the root's, or undefined for none. */")
            code.open("get version(): \(version) | undefined {")
            code.line("return this.root.version;")
            code.close()
        }

        let projection = projected ? ", this.projection" : ""
        if version != nil {
            code.blank()
            code.line(projected ? "/** Returns the handle with the same identity and no version; it keeps its projection. */" : "/** Returns the handle with the same identity and no version. */")
            code.open("withoutVersion(): \(name) {")
            if ids != nil {
                code.line("return this.version === undefined ? this : \(name).__unchecked(this.idText, undefined\(projection));")
            } else if !withPart {
                code.line("return this.version === undefined ? this : new \(name)(this.id, undefined\(projection));")
            } else if keyed {
                code.line("return this.version === undefined ? this : new \(name)(this.root, this.part, undefined\(projection));")
            } else {
                code.line("return this.version === undefined ? this : new \(name)(this.root.withoutVersion(), this.part\(projection));")
            }
            code.close()
        }

        if projected {
            code.blank()
            code.line("/**")
            code.line(" * Returns the handle reading its state through a projection, or through the full view for an empty name.")
            code.line(" * @throws {@link GesApiError} when the type declares no projection of that name.")
            code.line(" */")
            code.open("withProjection(projection: string): \(name) {")
            var arguments = withPart ? "this.root, this.part" : "this." + keyName
            if version != nil && own { arguments += ", this.version" }
            if ids != nil {
                code.line("if (projection !== \"\" && !\(name).__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @\(handle.name).\");")
                code.line("return \(name).__unchecked(\(arguments)\(version == nil ? ", undefined" : ""), projection);")
            } else {
                code.line("return new \(name)(\(arguments), projection);")
            }
            code.close()
            code.blank()
            code.line("/** @internal */")
            code.open("static __isProjection(projection: string): boolean {")
            code.line("return \(handle.projections.map { "projection === \(GesTypeScriptEmitter.quote($0))" }.joined(separator: " || "));")
            code.close()
        }

        code.blank()
        code.line("/** Whether both handles name the same object. */")
        code.open("equals(other: \(name)): boolean {")
        code.line("return \(withPart ? "this.root.equals(other.root) && " : "")this.\(keyName) === other.\(keyName);")
        code.close()
        code.blank()
        code.line(withPart ? "/** Orders by identity: the root, then the part, a Text by Unicode scalars. */" : "/** Orders by identity: the id, a Text by Unicode scalars. */")
        code.open("static compare(left: \(name), right: \(name)): number {")
        if withPart {
            code.line("const roots = \(rootName).compare(left.root, right.root);")
            code.line("if (roots !== 0) return roots;")
        }

        code.line(
            key.isText
                ? "return GesWireRules.compareText(left.\(keyName), right.\(keyName));"
                : "return left.\(keyName) < right.\(keyName) ? -1 : left.\(keyName) > right.\(keyName) ? 1 : 0;"
        )
        code.close()
        code.blank()
        code.line("/** The text form, such as `\(example(handle, root))`. */")
        code.open("toString(): string {")
        code.line("return this.toGesHandle().toString();")
        code.close()
        code.blank()
        code.line("/** Converts to a runtime handle. */")
        code.open("toGesHandle(): GesHandle {")
        let create: String
        let versionValue = versionValue(handle.version)
        if withPart && keyed {
            create = "GesHandle.createKeyed(\(typeName), this.root.toGesHandle(), \(keyValue(key, "this.part"))\(version == nil ? "" : ", " + versionValue))"
        } else if withPart {
            create = "GesHandle.createAttached(\(typeName), this.root.toGesHandle(), \(keyValue(key, "this.part")))"
        } else if version == nil {
            create = "GesHandle.create(\(typeName), \(keyValue(key, "this." + keyName)))"
        } else {
            create = "GesHandle.create(\(typeName), \(keyValue(key, "this." + keyName)), \(versionValue))"
        }
        if projected {
            code.line("const handle = \(create);")
            code.line("return this.projection === \"\" ? handle : handle.withProjection(this.projection);")
        } else {
            code.line("return \(create);")
        }
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Converts a runtime handle of this type.")
        code.line(" * @throws {@link GesApiError} for a handle of another type or out of its declared form.")
        code.line(" */")
        code.open("static fromGesHandle(handle: GesHandle): \(name) {")
        code.line("const value = \(name).matching(handle);")
        code.line("if (value === undefined) throw new GesApiError(\(GesTypeScriptEmitter.quote("The handle is no @" + handle.name + ".")));")
        code.line("return value;")
        code.close()
        code.blank()
        code.line("/** A runtime handle of this type, or undefined for a handle of another type or out of its declared form. */")
        code.open("static matching(handle: GesHandle): \(name) | undefined {")
        // A text form with a part but without a version reads as attached, so only a version marks the form.
        let form = withPart ? "!handle.hasPart || (handle.hasVersion && \(keyed ? "!" : "")handle.isKeyed)" : "handle.hasPart"
        code.line("if (handle.typeName !== \(typeName) || \(form)) return undefined;")
        let tail = projected ? ["projection"] : []
        if projected {
            code.line("const projection = handle.projection;")
            code.line("if (projection !== \"\" && !\(name).__isProjection(projection)) return undefined;")
        }

        if withPart {
            let root = root!
            let rootHandle =
                root.version == .none || keyed
                ? "GesHandle.create(\(GesTypeScriptEmitter.quote(root.name)), handle.id)"
                : "GesHandle.create(\(GesTypeScriptEmitter.quote(root.name)), handle.id, handle.version)"
            code.line("const root = \(rootName).matching(\(rootHandle));")
            code.line("if (root === undefined) return undefined;")
            keyRead(&code, key, "handle.part", "part")
            if keyedVersion {
                versionRead(&code, handle.version)
                code.line("return new \(name)(root, part, version\(self.tail(tail)));")
            } else {
                code.line("return new \(name)(root, part\(self.tail(tail)));")
            }
        } else if ids != nil {
            keyRead(&code, key, "handle.id", "id")
            code.line("if (!\(name).isIdText(id)) return undefined;")
            if version != nil { versionRead(&code, handle.version) }
            code.line("return \(name).__unchecked(id\(version == nil ? projected ? ", undefined" : "" : ", version")\(self.tail(tail)));")
        } else {
            keyRead(&code, key, "handle.id", "id")
            if version == nil {
                code.line("return new \(name)(id\(self.tail(tail)));")
            } else {
                versionRead(&code, handle.version)
                code.line("return new \(name)(id, version\(self.tail(tail)));")
            }
        }

        code.close()
        code.close()
    }

    static func tail(_ tail: [String]) -> String { tail.isEmpty ? "" : ", " + tail.joined(separator: ", ") }

    static func versionType(_ kind: GesHandleVersionKind) -> String? {
        switch kind {
        case .revision: "bigint"
        case .sha1, .sha256, .gesHash: "Uint8Array"
        default: nil
        }
    }

    static func versionValue(_ kind: GesHandleVersionKind) -> String {
        kind == .revision
            ? "this.version === undefined ? GesValue.nothing : GesValue.integer(this.version)"
            : "this.version === undefined ? GesValue.nothing : GesValue.bytes(this.version)"
    }

    static func versionRead(_ code: inout Code, _ kind: GesHandleVersionKind) {
        code.line(kind == .revision ? "const version = handle.version.integerValue;" : "const version = handle.version.bytesValue;")
        if kind != .revision { code.line("if (version !== undefined && version.length !== \(kind == .sha1 ? "20" : "32")) return undefined;") }
        code.line("if (version === undefined && !handle.version.isNothing) return undefined;")
    }

    static func keyValue(_ key: GesHandleKey, _ member: String) -> String { key.isText ? "GesValue.text(\(member))" : "GesValue.integer(\(member))" }

    static func keyRead(_ code: inout Code, _ key: GesHandleKey, _ expression: String, _ name: String) {
        if key.isText {
            code.line("const \(name) = \(expression).textValue;")
            code.line("if (\(name) === undefined || GesWireRules.utf8Length(\(name)) > \(number(key.maxLength))) return undefined;")
        } else {
            code.line("const \(name) = \(expression).integerValue;")
            code.line("if (\(name) === undefined || \(expression).hasUnit || \(name) < \(number(key.minimum))n || \(name) > \(number(key.maximum))n) return undefined;")
        }
    }

    static func keyDescription(_ key: GesHandleKey) -> String {
        key.isText ? "a Text of at most \(number(key.maxLength)) UTF-8 bytes" : "an integer between \(number(key.minimum)) and \(number(key.maximum))"
    }

    static func number(_ value: Int64) -> String { String(value) }

    // A text form for the documentation, such as `@Drone:7~120`.
    static func example(_ handle: GesModelHandle, _ root: GesModelHandle?) -> String {
        let owner = root ?? handle
        let text = "@" + handle.name + ":" + (owner.idValues?.example ?? (owner.id!.isText ? "north" : "7"))
        let revision = handle.version == .revision ? "~120" : ""
        if !handle.hasPart { return text + revision }
        let part = "/" + (handle.part!.isText ? "hangar" : "2")
        return handle.isKeyed ? text + part + revision : text + revision + part
    }
}
