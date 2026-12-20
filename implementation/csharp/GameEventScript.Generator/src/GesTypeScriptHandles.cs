// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The TypeScript class of a handle type, shared by wire code and models: an immutable `<Name>Handle` that holds the id, or the
// root and part of a type with a part, and the version where the type has one, as GesSwiftModelHandles. Integer ids and
// parts and revisions are bigints, hash versions Uint8Arrays. Equality and order use the identity only, a Text by Unicode
// scalars. The constructor throws GesApiError for an id or part outside the declared range or length. A type with
// projections also holds the projection a handle reads its state through, which equality ignores like GesHandle does.
internal static partial class GesTypeScriptHandles
{
    internal static void Handle(GesSchemaPlanner.Code code, List<GesModelHandle> handles, GesModelHandle handle, Action<string, string> declare)
    {
        var name = GesModelPlanner.HandleName(handle.Name);
        declare(name, $"the handle type @{handle.Name}");
        var typeName = GesTypeScriptEmitter.Quote(handle.Name);
        var withPart = handle.HasPart;
        // The canonical text of an id of several values, which the handle holds in idText.
        var ids = withPart ? null : handle.IdValues;
        var keyed = handle.IsKeyed;
        var own = !withPart || keyed;
        var root = withPart ? handles.Find(candidate => candidate.Name == handle.Root)! : null;
        var rootName = root is null ? "" : GesModelPlanner.HandleName(root.Name);
        var version = VersionType(handle.Version);
        var describe = handle.Version switch
        {
            GesHandleVersionKind.Revision => ", with its revision",
            GesHandleVersionKind.GesHash => ", with its content hash",
            GesHandleVersionKind.Sha1 => ", with its SHA-1 version",
            GesHandleVersionKind.Sha256 => ", with its SHA-256 version",
            _ => ""
        };
        var key = handle.Key;
        var keyType = key.IsText ? "string" : "bigint";
        var keyName = withPart ? "part" : ids is not null ? "idText" : "id";
        var of = handle.State.Length > 0 ? $"an object of `:{handle.State}` outside the host" : "an object without state outside the host";
        var rooted = !withPart ? "" : keyed ? ", keyed by a `@" + handle.Root + "`" : ", a part of a `@" + handle.Root + "`";
        var projected = handle.Projections.Count > 0;
        var keyedVersion = keyed && version is not null;
        code.Line("/**");
        code.Line($" * A handle `@{handle.Name}`: the identity of {of}{rooted}{describe}.");
        code.Line($" * Equality and order use the identity and ignore the version{(projected ? " and the projection" : "")}{(key.IsText ? "; a Text compares by Unicode scalars" : "")}.");
        code.Line(" */");
        code.Open($"export class {name} {{");
        code.Line("/** The name of the handle type, without `@`. */");
        code.Line($"static readonly typeName = {typeName};");
        if (withPart)
        {
            code.Line(keyed ? "/** The root, without a version. */" : "/** The root, whose version is the handle's. */");
            code.Line($"readonly root: {rootName};");
            code.Line(keyed ? "/** The part, which with the root's id names the object. */" : "/** The part of the root's object. */");
            code.Line($"readonly part: {keyType};");
            if (keyedVersion)
            {
                code.Line("/** The version of its own, or undefined for none. */");
                code.Line($"readonly version: {version} | undefined;");
            }
        }
        else
        {
            code.Line(ids is not null ? "/** The canonical text of the id, which equality, order and the wire use. */" : "/** The id. */");
            code.Line($"readonly {keyName}: {keyType};");
            if (version is not null)
            {
                code.Line("/** The version, or undefined for none. */");
                code.Line($"readonly version: {version} | undefined;");
            }
        }

        if (projected)
        {
            var names = string.Join(", ", handle.Projections.ConvertAll(projection => "`:" + projection + "`"));
            code.Line($"/** The projection the handle reads its state through, one of {names} without `:`; empty for the full view. */");
            code.Line("readonly projection: string;");
        }

        code.Blank();
        if (ids is not null) IdConstructor(code, name, ids, version, projected);
        else
        {
            code.Line("/**");
            code.Line(" * Creates a handle.");
            if (withPart) code.Line(keyed ? " * @param root - The root, whose version the handle drops." : " * @param root - The root, whose version is the handle's.");
            code.Line($" * @param {keyName} - The {keyName}, {KeyDescription(key)}.");
            if (version is not null && own) code.Line(" * @param version - The version, or undefined for none.");
            if (projected) code.Line(" * @param projection - The projection's name without `:`, or empty for the full view.");
            code.Line($" * @throws {{@link GesApiError}} when the {keyName} is out of its declared {(key.IsText ? "length" : "range")}{(projected ? " or the type declares no such projection" : "")}.");
            code.Line(" */");
            var parameters = new List<string>();
            if (withPart) parameters.Add($"root: {rootName}");
            parameters.Add($"{keyName}: {keyType}");
            if (version is not null && own) parameters.Add($"version: {version} | undefined = undefined");
            if (projected) parameters.Add("projection: string = \"\"");
            code.Open($"constructor({string.Join(", ", parameters)}) {{");
            var bound = GesTypeScriptEmitter.Quote($"The {keyName} of a @{handle.Name} is out of its declared {(key.IsText ? "length" : "range")}.");
            code.Line(key.IsText
                ? $"if (GesWireRules.utf8Length({keyName}) > {Number(key.MaxLength)}) throw new GesApiError({bound});"
                : $"if ({keyName} < {Number(key.Minimum)}n || {keyName} > {Number(key.Maximum)}n) throw new GesApiError({bound});");
            if (projected) code.Line($"if (projection !== \"\" && !{name}.__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @{handle.Name}.\");");
            if (withPart) code.Line(keyed && root!.Version != GesHandleVersionKind.None ? "this.root = root.withoutVersion();" : "this.root = root;");
            code.Line($"this.{keyName} = {keyName};");
            if (version is not null && own) code.Line("this.version = version;");
            if (projected) code.Line("this.projection = projection;");
            code.Close();
        }

        if (ids is not null) IdMembers(code, name, handle, ids, version, projected);
        if (withPart && !keyed && version is not null)
        {
            code.Blank();
            code.Line("/** The version: the root's, or undefined for none. */");
            code.Open($"get version(): {version} | undefined {{");
            code.Line("return this.root.version;");
            code.Close();
        }

        var projection = projected ? ", this.projection" : "";
        if (version is not null)
        {
            code.Blank();
            code.Line(projected ? "/** Returns the handle with the same identity and no version; it keeps its projection. */" : "/** Returns the handle with the same identity and no version. */");
            code.Open($"withoutVersion(): {name} {{");
            if (ids is not null) code.Line($"return this.version === undefined ? this : {name}.__unchecked(this.idText, undefined{projection});");
            else if (!withPart) code.Line($"return this.version === undefined ? this : new {name}(this.id, undefined{projection});");
            else if (keyed) code.Line($"return this.version === undefined ? this : new {name}(this.root, this.part, undefined{projection});");
            else code.Line($"return this.version === undefined ? this : new {name}(this.root.withoutVersion(), this.part{projection});");
            code.Close();
        }

        if (projected)
        {
            code.Blank();
            code.Line("/**");
            code.Line(" * Returns the handle reading its state through a projection, or through the full view for an empty name.");
            code.Line(" * @throws {@link GesApiError} when the type declares no projection of that name.");
            code.Line(" */");
            code.Open($"withProjection(projection: string): {name} {{");
            var arguments = withPart ? "this.root, this.part" : "this." + keyName;
            if (version is not null && own) arguments += ", this.version";
            if (ids is not null)
            {
                code.Line($"if (projection !== \"\" && !{name}.__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @{handle.Name}.\");");
                code.Line($"return {name}.__unchecked({arguments}{(version is null ? ", undefined" : "")}, projection);");
            }
            else code.Line($"return new {name}({arguments}, projection);");
            code.Close();
            code.Blank();
            code.Line("/** @internal */");
            code.Open("static __isProjection(projection: string): boolean {");
            code.Line($"return {string.Join(" || ", handle.Projections.ConvertAll(item => $"projection === {GesTypeScriptEmitter.Quote(item)}"))};");
            code.Close();
        }

        code.Blank();
        code.Line("/** Whether both handles name the same object. */");
        code.Open($"equals(other: {name}): boolean {{");
        code.Line($"return {(withPart ? "this.root.equals(other.root) && " : "")}this.{keyName} === other.{keyName};");
        code.Close();
        code.Blank();
        code.Line(withPart ? "/** Orders by identity: the root, then the part, a Text by Unicode scalars. */" : "/** Orders by identity: the id, a Text by Unicode scalars. */");
        code.Open($"static compare(left: {name}, right: {name}): number {{");
        if (withPart)
        {
            code.Line($"const roots = {rootName}.compare(left.root, right.root);");
            code.Line("if (roots !== 0) return roots;");
        }

        code.Line(key.IsText
            ? $"return GesWireRules.compareText(left.{keyName}, right.{keyName});"
            : $"return left.{keyName} < right.{keyName} ? -1 : left.{keyName} > right.{keyName} ? 1 : 0;");
        code.Close();
        code.Blank();
        code.Line($"/** The text form, such as `{Example(handle, root)}`. */");
        code.Open("toString(): string {");
        code.Line("return this.toGesHandle().toString();");
        code.Close();
        code.Blank();
        code.Line("/** Converts to a runtime handle. */");
        code.Open("toGesHandle(): GesHandle {");
        string create;
        var versionValue = VersionValue(handle.Version);
        if (withPart && keyed) create = $"GesHandle.createKeyed({typeName}, this.root.toGesHandle(), {KeyValue(key, "this.part")}{(version is null ? "" : ", " + versionValue)})";
        else if (withPart) create = $"GesHandle.createAttached({typeName}, this.root.toGesHandle(), {KeyValue(key, "this.part")})";
        else if (version is null) create = $"GesHandle.create({typeName}, {KeyValue(key, "this." + keyName)})";
        else create = $"GesHandle.create({typeName}, {KeyValue(key, "this." + keyName)}, {versionValue})";
        if (projected)
        {
            code.Line($"const handle = {create};");
            code.Line("return this.projection === \"\" ? handle : handle.withProjection(this.projection);");
        }
        else code.Line($"return {create};");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Converts a runtime handle of this type.");
        code.Line(" * @throws {@link GesApiError} for a handle of another type or out of its declared form.");
        code.Line(" */");
        code.Open($"static fromGesHandle(handle: GesHandle): {name} {{");
        code.Line($"const value = {name}.matching(handle);");
        code.Line($"if (value === undefined) throw new GesApiError({GesTypeScriptEmitter.Quote("The handle is no @" + handle.Name + ".")});");
        code.Line("return value;");
        code.Close();
        code.Blank();
        code.Line("/** A runtime handle of this type, or undefined for a handle of another type or out of its declared form. */");
        code.Open($"static matching(handle: GesHandle): {name} | undefined {{");
        // A text form with a part but without a version reads as attached, so only a version marks the form.
        var form = withPart ? $"!handle.hasPart || (handle.hasVersion && {(keyed ? "!" : "")}handle.isKeyed)" : "handle.hasPart";
        code.Line($"if (handle.typeName !== {typeName} || {form}) return undefined;");
        string[] tail = projected ? ["projection"] : [];
        if (projected)
        {
            code.Line("const projection = handle.projection;");
            code.Line($"if (projection !== \"\" && !{name}.__isProjection(projection)) return undefined;");
        }

        if (withPart)
        {
            var rootHandle = root!.Version == GesHandleVersionKind.None || keyed
                ? $"GesHandle.create({GesTypeScriptEmitter.Quote(root.Name)}, handle.id)"
                : $"GesHandle.create({GesTypeScriptEmitter.Quote(root.Name)}, handle.id, handle.version)";
            code.Line($"const root = {rootName}.matching({rootHandle});");
            code.Line("if (root === undefined) return undefined;");
            KeyRead(code, key, "handle.part", "part");
            if (keyedVersion)
            {
                VersionRead(code, handle.Version);
                code.Line($"return new {name}(root, part, version{Tail(tail)});");
            }
            else code.Line($"return new {name}(root, part{Tail(tail)});");
        }
        else if (ids is not null)
        {
            KeyRead(code, key, "handle.id", "id");
            code.Line($"if (!{name}.isIdText(id)) return undefined;");
            if (version is not null) VersionRead(code, handle.Version);
            code.Line($"return {name}.__unchecked(id{(version is null ? projected ? ", undefined" : "" : ", version")}{Tail(tail)});");
        }
        else
        {
            KeyRead(code, key, "handle.id", "id");
            if (version is null) code.Line($"return new {name}(id{Tail(tail)});");
            else
            {
                VersionRead(code, handle.Version);
                code.Line($"return new {name}(id, version{Tail(tail)});");
            }
        }

        code.Close();
        code.Close();
    }

    private static string Tail(string[] tail) => tail.Length == 0 ? "" : ", " + string.Join(", ", tail);

    internal static string? VersionType(GesHandleVersionKind kind) => kind switch
    {
        GesHandleVersionKind.Revision => "bigint",
        GesHandleVersionKind.Sha1 or GesHandleVersionKind.Sha256 or GesHandleVersionKind.GesHash => "Uint8Array",
        _ => null
    };

    private static string VersionValue(GesHandleVersionKind kind) => kind == GesHandleVersionKind.Revision
        ? "this.version === undefined ? GesValue.nothing : GesValue.integer(this.version)"
        : "this.version === undefined ? GesValue.nothing : GesValue.bytes(this.version)";

    private static void VersionRead(GesSchemaPlanner.Code code, GesHandleVersionKind kind)
    {
        code.Line(kind == GesHandleVersionKind.Revision ? "const version = handle.version.integerValue;" : "const version = handle.version.bytesValue;");
        if (kind != GesHandleVersionKind.Revision)
            code.Line($"if (version !== undefined && version.length !== {(kind == GesHandleVersionKind.Sha1 ? "20" : "32")}) return undefined;");
        code.Line("if (version === undefined && !handle.version.isNothing) return undefined;");
    }

    private static string KeyValue(GesHandleKey key, string member) => key.IsText ? $"GesValue.text({member})" : $"GesValue.integer({member})";

    private static void KeyRead(GesSchemaPlanner.Code code, GesHandleKey key, string expression, string name)
    {
        if (key.IsText)
        {
            code.Line($"const {name} = {expression}.textValue;");
            code.Line($"if ({name} === undefined || GesWireRules.utf8Length({name}) > {Number(key.MaxLength)}) return undefined;");
        }
        else
        {
            code.Line($"const {name} = {expression}.integerValue;");
            code.Line($"if ({name} === undefined || {expression}.hasUnit || {name} < {Number(key.Minimum)}n || {name} > {Number(key.Maximum)}n) return undefined;");
        }
    }

    private static string KeyDescription(GesHandleKey key)
        => key.IsText ? $"a Text of at most {Number(key.MaxLength)} UTF-8 bytes" : $"an integer between {Number(key.Minimum)} and {Number(key.Maximum)}";

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    // A text form for the documentation, such as `@Drone:7~120`.
    private static string Example(GesModelHandle handle, GesModelHandle? root)
    {
        var owner = root ?? handle;
        var text = "@" + handle.Name + ":" + (owner.IdValues is { } ids ? ids.Example : owner.Id.IsText ? "north" : "7");
        var revision = handle.Version == GesHandleVersionKind.Revision ? "~120" : "";
        if (!handle.HasPart) return text + revision;
        var part = "/" + (handle.Part.IsText ? "hangar" : "2");
        return handle.IsKeyed ? text + part + revision : text + revision + part;
    }
}
