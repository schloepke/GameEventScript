// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Generator;

/// <summary>A target language of generated schema code.</summary>
public enum GesSchemaLanguage
{
    /// <summary>C# 9, which Unity compiles.</summary>
    CSharp,

    /// <summary>Swift 6.</summary>
    Swift,

    /// <summary>
    /// TypeScript 5 or later in strict mode as ES modules, which import only <c>@gameeventscript/runtime</c> and
    /// <c>@gameeventscript/network</c>: wire code without GES value conversions and models with them.
    /// </summary>
    TypeScript
}

/// <summary>The visibility of generated types.</summary>
public enum GesSchemaAccess
{
    /// <summary>Visible to every module.</summary>
    Public,

    /// <summary>Visible within the module that compiles the generated code.</summary>
    Internal
}

/// <summary>How generated code is divided into files.</summary>
public enum GesSchemaSplit
{
    /// <summary>One file with every generated type.</summary>
    None,

    /// <summary>A file per declaration, named after it, and the shared part in a file whose name begins with <c>_</c>.</summary>
    Schema,

    /// <summary>A file per schema source with every type it declares, and the shared part in a file whose name begins with
    /// <c>_</c>.</summary>
    File
}

/// <summary>A generated file: its name within the output directory and its text.</summary>
public sealed class GesGeneratedFile
{
    internal GesGeneratedFile(string path, string text)
    {
        Path = path;
        Text = text;
    }

    /// <summary>Gets the file name, relative to the output directory.</summary>
    public string Path { get; }

    /// <summary>Gets the text, ending with a line break.</summary>
    public string Text { get; }
}

/// <summary>How schema code is generated.</summary>
public sealed class GesSchemaGenerateOptions
{
    /// <summary>Gets or sets the target language.</summary>
    public GesSchemaLanguage Language { get; set; } = GesSchemaLanguage.CSharp;

    /// <summary>
    /// Gets or sets the namespace of the generated types, dot-separated identifiers or empty for none. C# declares it as a
    /// namespace and Swift as nested enums, so that generated names cannot collide with types of the app.
    /// </summary>
    public string Namespace { get; set; } = "";

    /// <summary>Gets or sets the visibility of the generated types.</summary>
    public GesSchemaAccess Access { get; set; } = GesSchemaAccess.Public;

    /// <summary>
    /// Gets or sets whether records also convert to and from GES values and messages, through the schema sources the code
    /// embeds and binds once per type, and whether model types convert to and from the same plain values. The conversion
    /// allocates and is meant for values from scripts and for converting between models and wire records, not the hot path.
    /// </summary>
    public bool Values { get; set; }

    /// <summary>
    /// Gets or sets whether generated model types also offer themselves to scripts as external types: a value conversion per
    /// type and a generated <c>GesTypes</c> catalog and constructor registry that implement the Runtime's external-type
    /// contracts, without the Bridge, macros or Reflection. Only model generation takes it.
    /// </summary>
    public bool Bindings { get; set; }

    /// <summary>
    /// Gets or sets whether generated model roots also read GES document text: each root a <c>FromDocument</c> (Swift
    /// <c>init(document:)</c>) that requires the header <c>:Schema(:Name)</c>, checks the document against the embedded schema
    /// sources, applies defaults and converts, and one type per generation that reads any root by its header, <c>Document</c>
    /// inside the namespace and <c>ModelDocument</c> without one. It includes <see cref="Values"/>. The code reads text and
    /// does no file I/O. Only model generation takes it.
    /// </summary>
    public bool Documents { get; set; }

    /// <summary>
    /// Gets or sets whether model generation also writes a typed store <c>&lt;Name&gt;Store</c> for every handle type whose
    /// state is a model root, whose id is Text and that has no root (specs/Schemas.md#model-stores). It reads, holds
    /// and resolves the states of that type and includes <see cref="Documents"/>. Only model generation takes it.
    /// </summary>
    public bool Stores { get; set; }

    /// <summary>
    /// Gets or sets whether generated Swift classes keep the dynamic exclusivity checks of their stored properties. By
    /// default they mark them <c>@exclusivity(unchecked)</c>, which halves the time of reading and writing; overlapping
    /// accesses to one record, such as passing a list <c>inout</c> while the record reads into it, are then undefined
    /// instead of a trap. C# has no such checks, so this does not change C# output.
    /// </summary>
    public bool CheckedExclusivity { get; set; }

    /// <summary>
    /// Gets or sets the leading part of the Swift <see cref="Namespace"/> that another generation of the module declares, or
    /// null for none, the default. This generation extends it instead of declaring it again: with the namespace
    /// <c>Game.Panels</c> and <c>Game</c> here it writes <c>extension Game { enum Panels { … } }</c>, and with <c>Game</c> for
    /// both it writes <c>extension Game { … }</c>. It must be a leading part of the namespace, else <c>generate.usage</c>.
    /// Wire code with <see cref="Models"/> extends the part it shares with the models' namespace on its own. C# merges
    /// namespaces, so C# generation rejects it with <c>generate.usage</c>.
    /// </summary>
    public string? ExtendNamespace { get; set; }

    /// <summary>
    /// Gets or sets how the code is divided into files. <see cref="GesSchemaSplit.None"/>, the default, is the single text of
    /// <c>Generate</c> and <c>GenerateModels</c>; the other choices are the files of <c>GenerateFiles</c> and
    /// <c>GenerateModelFiles</c>.
    /// </summary>
    public GesSchemaSplit Split { get; set; }

    /// <summary>
    /// Gets or sets the namespace of the model code that wire code shares types with, or null for none, the default. With it,
    /// wire code uses that namespace's packed types instead of declaring its own, so a List of them is one array in both,
    /// and converts each wire record directly to and from the model of the same schema that a model root of any group
    /// reaches. An empty string is the global namespace. Only wire generation takes it.
    /// </summary>
    public string? Models { get; set; }

    /// <summary>
    /// Gets or sets the name of a schema set type to declare in the namespace, or null for none, the default: a C# static class
    /// or Swift enum that holds the embedded schema sources parsed once, the parameter values of this generation, a hash over
    /// both and the binding of schemas, networks and documents against them. The generated conversions, network bindings and
    /// document readers then use it instead of a private helper, and other generations share it through
    /// <see cref="UseSchemaSet"/>. It must be an identifier; it excludes <see cref="UseSchemaSet"/>.
    /// </summary>
    public string? SchemaSet { get; set; }

    /// <summary>
    /// Gets or sets the qualified name of a schema set type that another generation declares with <see cref="SchemaSet"/>,
    /// or null for none, the default. The generated conversions, network bindings and document readers use that type, which
    /// may live in another namespace, assembly or module, and this generation declares no sources of its own. The bindings
    /// still compare the generated hashes on first use.
    /// </summary>
    public string? UseSchemaSet { get; set; }

    /// <summary>
    /// Gets or sets the Swift modules that the generated files import beside the runtime, such as the module that declares the
    /// <see cref="UseSchemaSet"/> type. C# names types with qualified names, so C# generation rejects it with
    /// <c>generate.usage</c>.
    /// </summary>
    public IReadOnlyList<string> Imports { get; set; } = [];

    /// <summary>
    /// Gets or sets the namespace of another model generation of the same module or assembly whose model types this model
    /// generation uses, or null for none, the default; an empty string is the global namespace. Every schema, protocol, handle
    /// type and tag set that <see cref="UseModelRoots"/> reach and that this generation lays out exactly alike, together with
    /// everything it holds, is referenced in that namespace instead of being generated again; the roots of this generation and
    /// everything else are generated as before (specs/Schemas.md#shared-models). The other generation converts values whenever
    /// this one does. It must differ from <see cref="Namespace"/>, and it excludes <see cref="Bindings"/>. Only model
    /// generation takes it.
    /// </summary>
    public string? UseModels { get; set; }

    /// <summary>
    /// Gets or sets the model roots of the generation that <see cref="UseModels"/> names, as that generation was given them;
    /// <see cref="UseModels"/> requires at least one.
    /// </summary>
    public IReadOnlyList<string> UseModelRoots { get; set; } = [];

    /// <summary>
    /// Gets or sets the text appended to the name of every generated message type, empty for none, the default: with
    /// <c>Message</c>, the message <c>Move</c> generates the type <c>MoveMessage</c>. It consists of ASCII letters, digits and
    /// underscores, else generation fails with <c>generate.usage</c>. It names the messages of wire code and the model messages
    /// of model code alike, and wire code with <see cref="Models"/> names the models' messages with it, so those models take the
    /// same suffix. It changes only generated type names: message sets, the cases and fields of message sets, route members,
    /// GES message names, hashes, documents and wire bytes keep the declared name, so generations with different suffixes
    /// interoperate.
    /// </summary>
    public string MessageSuffix { get; set; } = "";
}

/// <summary>
/// A generation request that cannot be carried out, such as a name that two generated members share. Callers branch on
/// <see cref="Code"/>, a stable <c>generate.*</c> code; the message is informative text.
/// </summary>
public sealed class GesGeneratorException : Exception
{
    internal const string Usage = "generate.usage";
    internal const string NameCollision = "generate.nameCollision";
    internal const string InvalidNamespace = "generate.invalidNamespace";
    internal const string Unsupported = "generate.unsupported";

    internal GesGeneratorException(string code, string message) : base(message) => Code = code;

    /// <summary>Gets the stable <c>generate.*</c> code.</summary>
    public string Code { get; }
}
