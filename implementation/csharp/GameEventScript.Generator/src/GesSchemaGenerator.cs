// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

/// <summary>
/// Generates code and layouts from schemas at build time. Every type reached from the roots is bound once with the given
/// parameters, so a type that several roots share appears once. The generator belongs to build tools and is never part of
/// a game.
/// </summary>
public static class GesSchemaGenerator
{
    /// <summary>
    /// Writes the language-neutral layout of the roots as canonical JSON, the input of every code emitter. Every port writes
    /// identical text for identical schemas and parameters.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas, messages or message sets to generate, in the order the output names them.</param>
    /// <param name="parameters">A value for every parameter the roots reach.</param>
    /// <returns>The JSON text, ending with a line break.</returns>
    /// <exception cref="ArgumentException">A root is not declared.</exception>
    /// <exception cref="GesGeneratorException">No root is given.</exception>
    /// <exception cref="GesSchemaException">A root cannot be bound, for example because a parameter has no value.</exception>
    public static string Layout(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        return GesSchemaLayoutJson.Write(GesSchemaLayoutBuilder.Build(set, roots, parameters));
    }

    /// <summary>
    /// Generates code for the roots and every type they reach: a type per schema that writes and reads its records with
    /// the bytes, error codes and paths of <see cref="GesSchemaWriter"/> and <see cref="GesSchemaReader"/>. Every port
    /// writes identical text for identical schemas, parameters and options.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas to generate, in the order the header names them.</param>
    /// <param name="parameters">A value for every parameter the roots reach; they become constants of the code.</param>
    /// <param name="options">The language, namespace and visibility.</param>
    /// <returns>The source text, ending with a line break.</returns>
    /// <exception cref="ArgumentException">A root is not declared.</exception>
    /// <exception cref="GesSchemaException">A root cannot be bound, for example because a parameter has no value.</exception>
    /// <exception cref="GesGeneratorException">No root is given, the namespace is invalid, two generated names collide, or
    /// a reached type cannot be generated yet.</exception>
    public static string Generate(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters, GesSchemaGenerateOptions options)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        if (options is null) throw new ArgumentNullException(nameof(options));
        if (options.Split != GesSchemaSplit.None) throw new GesGeneratorException(GesGeneratorException.Usage, "Split code consists of several files; GenerateFiles returns them.");
        return GesCodeFiles.Single(Wire(set, roots, parameters, options, out _));
    }

    /// <summary>
    /// Generates the code of <see cref="Generate"/> as several files: one per declaration or per schema source as
    /// <see cref="GesSchemaGenerateOptions.Split"/> chooses, a shared file whose name begins with <c>_</c> for the namespace and
    /// the embedded schema sources, and last the manifest <c>.ges-generated.json</c>, which names the options, roots,
    /// parameters, hashes and files. Nested types stay in the file of their record. Every port writes identical files.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas to generate, in the order the manifest names them.</param>
    /// <param name="parameters">A value for every parameter the roots reach; they become constants of the code.</param>
    /// <param name="options">The language, namespace, visibility and split.</param>
    /// <returns>The files ordered by name, and the manifest last.</returns>
    /// <exception cref="ArgumentException">A root is not declared.</exception>
    /// <exception cref="GesSchemaException">A root cannot be bound, for example because a parameter has no value.</exception>
    /// <exception cref="GesGeneratorException">No root or no split is given, the namespace is invalid, two generated names or
    /// two file names that differ only in ASCII case collide, or a reached type cannot be generated yet.</exception>
    public static IReadOnlyList<GesGeneratedFile> GenerateFiles(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters, GesSchemaGenerateOptions options)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        if (options is null) throw new ArgumentNullException(nameof(options));
        var document = Wire(set, roots, parameters, options, out var layout);
        var types = layout.Types;
        var keys = layout.Roots;
        // A message type carries the message suffix, so the layout knows its source; tag sets and networks keep their names.
        return GesCodeFiles.Split(
            document,
            options.Split,
            owner => types.Find(type => type.Name == owner)?.Source ?? set.SourceName(owner),
            set.HandleSourceName,
            files => Manifest(options, model: false, layout.RootNames, name => layout.RootHashes(keys[layout.RootNames.IndexOf(name)]), layout.Parameters, files));
    }

    /// <summary>
    /// Lists the warnings of a wire generation that <see cref="Generate"/> or <see cref="GenerateFiles"/> carries out with
    /// the same arguments, in root order: <c>generate.clientOwnedStore</c> once for each network whose client owns stores
    /// when TypeScript is generated, since the TypeScript client holds no objects and answers those stores as an owner
    /// without objects. Every port lists identical warnings.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas, messages, message sets or networks to generate.</param>
    /// <param name="parameters">A value for every parameter the roots reach.</param>
    /// <param name="options">The options of the generation; only the language and the message suffix matter.</param>
    /// <returns>The warnings, empty when there are none.</returns>
    /// <exception cref="ArgumentException">A root is not declared.</exception>
    /// <exception cref="GesGeneratorException">No root is given.</exception>
    /// <exception cref="GesSchemaException">A root cannot be bound, for example because a parameter has no value.</exception>
    public static IReadOnlyList<GesGeneratorWarning> Warnings(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters, GesSchemaGenerateOptions options)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (parameters is null) throw new ArgumentNullException(nameof(parameters));
        if (options is null) throw new ArgumentNullException(nameof(options));
        var warnings = new List<GesGeneratorWarning>();
        if (options.Language != GesSchemaLanguage.TypeScript) return warnings;
        foreach (var network in GesSchemaLayoutBuilder.Build(set, roots, parameters, options.MessageSuffix).Networks)
        {
            // The views of one type are one group of objects.
            var owned = new List<string>();
            foreach (var owner in network.Lines)
                if (owner.Side == "client" && !owned.Contains("@" + owner.Handle)) owned.Add("@" + owner.Handle);
            if (owned.Count == 0) continue;
            warnings.Add(new GesGeneratorWarning(
                GesGeneratorWarning.ClientOwnedStore,
                $"The TypeScript client of the network '{network.Name}' holds no objects of {string.Join(", ", owned)}, which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests."));
        }

        return warnings;
    }

    private static GesCodeDocument Wire(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters, GesSchemaGenerateOptions options, out GesSchemaLayout layout)
    {
        if (options.Bindings) throw new GesGeneratorException(GesGeneratorException.Usage, "Bindings concern model code; wire code converts through Values.");
        if (options.Documents) throw new GesGeneratorException(GesGeneratorException.Usage, "Documents concern model code; wire code converts through Values.");
        if (options.Stores) throw new GesGeneratorException(GesGeneratorException.Usage, "Stores concern model code; wire code converts through Values.");
        if (options.UseModels.Count > 0) throw new GesGeneratorException(GesGeneratorException.Usage, "Using another generation's models concerns model code; wire code shares models through Models.");
        if (options.Language == GesSchemaLanguage.TypeScript) GesTypeScriptEmitter.CheckWireOptions(options);
        // Both namespaces are checked first, so that an invalid one reports itself rather than a collision.
        var keywords = Keywords(options.Language);
        var wireSpace = GesSchemaPlanner.Namespace(options.Namespace, keywords);
        var modelSpace = options.Models is null ? null : GesSchemaPlanner.Namespace(options.Models, keywords);
        var extended = CheckExtendNamespace(options);
        if (options.Language == GesSchemaLanguage.Swift)
        {
            GesSchemaPlanner.CheckSwiftNamespace(wireSpace, options.Namespace, modelSpace is null ? null : "wire code");
            if (modelSpace is not null) GesSchemaPlanner.CheckSwiftNamespace(modelSpace, options.Models!, "models");
        }

        // Wire records and models of one schema share its name, so they need different namespaces.
        if (modelSpace is not null && string.Join(".", modelSpace) == string.Join(".", wireSpace))
            throw new GesGeneratorException(
                GesGeneratorException.NameCollision,
                $"The models live in the namespace of the wire code ('{options.Models}'), where a wire record and the model of its schema would share a name; generate them into different namespaces.");
        CheckMessageSuffix(options.MessageSuffix);
        layout = GesSchemaLayoutBuilder.Build(set, roots, parameters, options.MessageSuffix);
        foreach (var type in layout.Types) RefuseTemporal(type.Fields);
        // TypeScript code binds a network from its layout, which holds the store views as further roots; the code declares them too.
        string? networkLayout = null;
        if (options.Language == GesSchemaLanguage.TypeScript && layout.Networks.Count > 0)
        {
            var withViews = new List<string>(roots);
            while (true)
            {
                var added = false;
                foreach (var view in GesTypeScriptEmitter.StoreViews(layout))
                {
                    if (withViews.Contains(view)) continue;
                    withViews.Add(view);
                    added = true;
                }

                if (!added) break;
                layout = GesSchemaLayoutBuilder.Build(set, withViews, parameters, options.MessageSuffix);
            }

            networkLayout = GesSchemaLayoutJson.Write(layout);
        }

        var types = GesSchemaPlanner.Plan(layout);
        CheckMessageNames(layout, types);
        // Packed records are model types over one word, which wire code declares itself unless it shares those of models.
        var packed = layout.Types.FindAll(type => type.PackedWidth > 0).ConvertAll(type => type.Name);
        var shared = packed.Count > 0 && options.Models is null ? GesModelLayoutBuilder.Build(set, layout.Types.FindAll(type => type.PackedWidth > 0).ConvertAll(type => type.Lookup)) : null;
        // With models, wire records that a model root reaches convert to their model directly.
        var models = options.Models is null ? null : GesModelLayoutBuilder.Converted(set, layout, options.MessageSuffix);
        // Where one namespace continues the other, its next component must not take the name of a type in the shorter one. The
        // models' namespace holds every type of the model groups whose models the wire code converts to;
        // the wire namespace holds the wire types without the packed ones, which the models declare, and instead the
        // `<Name>Wire` members of packed roots and the helper of computed fields.
        HashSet<string>? wireNames = null;
        if (modelSpace is not null)
        {
            wireNames = GesSchemaPlanner.TopLevel(types, GesSchemaPlanner.TagSets(types, ""), layout.Networks);
            foreach (var name in packed)
            {
                wireNames.Remove(name);
                if (layout.Roots.Contains(name)) wireNames.Add(name + "Wire");
            }

            if (wireSpace.Count > 0 && (layout.Types.Exists(type => type.Computed.Length > 0) || GesRulePlan.All(layout, types).Count > 0)) wireNames.Add(GesComputedEmitter.Helper(options.Namespace, ""));
            var modelNames = models is null ? new HashSet<string>(StringComparer.Ordinal) : GesModelPlanner.TopLevel(models, options.Language == GesSchemaLanguage.Swift);
            foreach (var name in packed) modelNames.Add(name);
            var common = 0;
            while (common < wireSpace.Count && common < modelSpace.Count && wireSpace[common] == modelSpace[common]) common++;
            if (common == modelSpace.Count && common < wireSpace.Count && modelNames.Contains(wireSpace[common]))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The namespace '{options.Namespace}' of the wire code continues the models' namespace with '{wireSpace[common]}', the name of a model type there.");
            if (common == wireSpace.Count && common < modelSpace.Count && wireNames.Contains(modelSpace[common]))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The namespace '{options.Models}' of the models continues the wire code's namespace with '{modelSpace[common]}', the name of a wire type there.");
        }

        return options.Language switch
        {
            GesSchemaLanguage.CSharp => GesCSharpEmitter.Emit(layout, types, options, shared, models),
            GesSchemaLanguage.TypeScript => GesTypeScriptEmitter.Emit(layout, types, options, networkLayout),
            _ => GesSwiftEmitter.Emit(layout, types, options, shared, models, extended, wireNames)
        };
    }

    private static HashSet<string> Keywords(GesSchemaLanguage language) => language switch
    {
        GesSchemaLanguage.CSharp => GesCSharpEmitter.Keywords,
        GesSchemaLanguage.TypeScript => GesTypeScriptEmitter.Keywords,
        _ => GesSwiftEmitter.Keywords
    };

    /// <summary>
    /// Lists the wire roots of a group: the declarations marked <c>wire(group)</c>, or <c>wire</c> for the group
    /// <c>default</c>, in declaration order.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="group">The group.</param>
    /// <returns>The names, empty when the group has no root.</returns>
    public static IReadOnlyList<string> WireRoots(GesSchemaSet set, string group) => Roots(set, group, wire: true);

    /// <summary>
    /// Lists the model roots of a group: the schemas marked <c>model(group)</c>, or <c>model</c> for the group
    /// <c>default</c>, in declaration order.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="group">The group.</param>
    /// <returns>The names, empty when the group has no root.</returns>
    public static IReadOnlyList<string> ModelRoots(GesSchemaSet set, string group) => Roots(set, group, wire: false);

    /// <summary>
    /// Writes the language-neutral model layout of the roots as canonical JSON: every schema they reach, described without
    /// binding, since models are never encoded. Every port writes identical text.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas to generate as models, in the order the output names them.</param>
    /// <returns>The JSON text, ending with a line break.</returns>
    /// <exception cref="GesSchemaException">A root is not declared.</exception>
    /// <exception cref="GesGeneratorException">No root is given, a root is no schema, or a reached type has no model type.</exception>
    public static string ModelLayout(GesSchemaSet set, IReadOnlyList<string> roots)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        return GesModelLayoutJson.Write(GesModelLayoutBuilder.Build(set, roots, checkNames: false));
    }

    /// <summary>
    /// Generates model types for the roots and every schema they reach: plain values with value equality that are never
    /// encoded, so they need no ranges, steps or parameter values and may use document-only types. Every port writes
    /// identical text for identical schemas and options.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas to generate as models, in the order the header names them.</param>
    /// <param name="options">The language, namespace and visibility; <see cref="GesSchemaGenerateOptions.Values"/> adds plain
    /// GES values, and <see cref="GesSchemaGenerateOptions.CheckedExclusivity"/> concerns wire code and must stay off.</param>
    /// <returns>The source text, ending with a line break.</returns>
    /// <exception cref="GesSchemaException">A root is not declared.</exception>
    /// <exception cref="GesGeneratorException">No root is given, a root is no schema, an option concerns wire code, the
    /// namespace is invalid, two generated names collide, or a reached type has no model type.</exception>
    public static string GenerateModels(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaGenerateOptions options)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (options is null) throw new ArgumentNullException(nameof(options));
        if (options.Split != GesSchemaSplit.None) throw new GesGeneratorException(GesGeneratorException.Usage, "Split code consists of several files; GenerateModelFiles returns them.");
        return GesCodeFiles.Single(Models(set, roots, options, out _));
    }

    /// <summary>
    /// Generates the model types of <see cref="GenerateModels"/> as several files: one per declaration or per schema source
    /// as <see cref="GesSchemaGenerateOptions.Split"/> chooses, with the protocol of a schema in its file, a shared file
    /// whose name begins with <c>_</c> for the namespace, the conversions and the helpers, and last the manifest
    /// <c>.ges-generated.json</c>. Every port writes identical files.
    /// </summary>
    /// <param name="set">The schemas.</param>
    /// <param name="roots">The schemas to generate as models, in the order the manifest names them.</param>
    /// <param name="options">The language, namespace, visibility, conversions and split.</param>
    /// <returns>The files ordered by name, and the manifest last.</returns>
    /// <exception cref="GesSchemaException">A root is not declared.</exception>
    /// <exception cref="GesGeneratorException">No root or no split is given, a root is no schema, an option concerns wire
    /// code, the namespace is invalid, two generated names or two file names that differ only in ASCII case collide, or a
    /// reached type has no model type.</exception>
    public static IReadOnlyList<GesGeneratedFile> GenerateModelFiles(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaGenerateOptions options)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (options is null) throw new ArgumentNullException(nameof(options));
        var document = Models(set, roots, options, out var layout);
        // A message type may carry the message suffix, so its source is found by its declared name.
        string Source(string owner) => layout.Types.Find(type => type.Name == owner) is { } type
            ? type.Kind == GesSchemaKind.Schema ? set.SourceName(type.Declared) : set.MessageSourceName(type.Declared)
            : set.SourceName(owner);
        return GesCodeFiles.Split(document, options.Split, Source, set.HandleSourceName, files => Manifest(options, model: true, layout.Roots, root => (layout.Type(root).Hash, null), [], files));
    }

    // Code for date and time fields is not generated yet; their layouts describe them (specs/Schemas.md#date-and-time).
    private static void RefuseTemporal(List<GesLayoutField> fields)
    {
        foreach (var field in fields) RefuseTemporal(field);
    }

    private static void RefuseTemporal(GesLayoutField field)
    {
        var encoding = field.Encoding;
        if (encoding.Kind == GesLayoutKind.Temporal) throw Temporal(encoding.TemporalKind, field.Path);
        if (encoding.Element is { } element) RefuseTemporal(element);
        RefuseTemporal(encoding.Alternatives);
        RefuseTemporal(encoding.IdFields);
    }

    private static void RefuseTemporal(List<GesModelField> fields)
    {
        foreach (var field in fields) RefuseTemporal(field);
    }

    private static void RefuseTemporal(GesModelField field)
    {
        var value = field.Value;
        if (value.Kind == GesModelKind.Temporal) throw Temporal(value.Temporal, field.Path);
        if (value.Element is { } element) RefuseTemporal(element);
        RefuseTemporal(value.Alternatives);
    }

    private static GesGeneratorException Temporal(GesSchemaTypeKind kind, string path)
        => new(GesGeneratorException.Unsupported, $"Generated code does not support the {kind} at '{path}' yet; `ges schema layout` describes date and time fields.");

    // How many leading components of the namespace another generation declares: those of ExtendNamespace, which is Swift's
    // alone, whose namespaces are enums, and must lead the namespace.
    private static int CheckExtendNamespace(GesSchemaGenerateOptions options)
    {
        if (options.ExtendNamespace is null) return 0;
        if (options.Language == GesSchemaLanguage.CSharp)
            throw new GesGeneratorException(GesGeneratorException.Usage, "Extending namespace components concerns Swift, whose namespaces are enums; C# merges namespaces.");
        if (options.Language == GesSchemaLanguage.TypeScript)
            throw new GesGeneratorException(GesGeneratorException.Usage, "Extending namespace components concerns Swift, whose namespaces are enums; TypeScript modules have none.");
        var space = GesSchemaPlanner.Namespace(options.Namespace, GesSwiftEmitter.Keywords);
        var extended = GesSchemaPlanner.Namespace(options.ExtendNamespace, GesSwiftEmitter.Keywords);
        var leading = extended.Count > 0 && extended.Count <= space.Count;
        for (var index = 0; leading && index < extended.Count; index++) leading = extended[index] == space[index];
        if (!leading)
            throw new GesGeneratorException(GesGeneratorException.Usage, $"'{options.ExtendNamespace}' is no leading part of the namespace '{options.Namespace}', which the generation would extend.");
        return extended.Count;
    }

    private static GesCodeDocument Models(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaGenerateOptions options, out GesModelLayout layout)
    {
        if (options.CheckedExclusivity) throw new GesGeneratorException(GesGeneratorException.Usage, "Checked exclusivity concerns wire code, not models.");
        CheckMessageSuffix(options.MessageSuffix);
        var extended = CheckExtendNamespace(options);
        if (options.Language == GesSchemaLanguage.Swift) GesSchemaPlanner.CheckSwiftNamespace(GesSchemaPlanner.Namespace(options.Namespace, GesSwiftEmitter.Keywords), options.Namespace, null);
        if (options.Models is not null) throw new GesGeneratorException(GesGeneratorException.Usage, "Models concern wire code, which shares their types; models do not name another namespace.");
        if (options.Language == GesSchemaLanguage.TypeScript) GesTypeScriptModelEmitter.CheckModelOptions(options);
        layout = GesModelLayoutBuilder.Build(set, roots, options.MessageSuffix);
        foreach (var type in layout.Types) RefuseTemporal(type.Fields);
        if (options.UseModels.Count > 0) UseModels(set, layout, options);
        // Reading documents converts through the plain values, and stores read documents.
        var effective = (options.Documents || options.Stores) && !(options.Values && options.Documents)
            ? new GesSchemaGenerateOptions
            {
                Language = options.Language,
                Namespace = options.Namespace,
                Access = options.Access,
                Values = true,
                Bindings = options.Bindings,
                Documents = true,
                Stores = options.Stores,
                Split = options.Split,
                ExtendNamespace = options.ExtendNamespace,
                SchemaSet = options.SchemaSet,
                UseSchemaSet = options.UseSchemaSet,
                Imports = options.Imports,
                MessageSuffix = options.MessageSuffix,
                UseModels = options.UseModels
            }
            : options;
        return effective.Language switch
        {
            GesSchemaLanguage.CSharp => GesCSharpModelEmitter.Emit(layout, effective),
            GesSchemaLanguage.TypeScript => GesTypeScriptModelEmitter.Emit(layout, effective),
            _ => GesSwiftModelEmitter.Emit(layout, effective, extended)
        };
    }

    // References what the generations that UseModels name declare alike instead of generating it again, each part from the
    // first of them that declares it (specs/Schemas.md#shared-models).
    private static void UseModels(GesSchemaSet set, GesModelLayout layout, GesSchemaGenerateOptions options)
    {
        var swift = options.Language == GesSchemaLanguage.Swift;
        if (options.Bindings)
            throw new GesGeneratorException(GesGeneratorException.Usage, "Bindings register the external types of this generation's models; a generation that uses another one's models has none.");
        var keywords = swift ? GesSwiftEmitter.Keywords : GesCSharpEmitter.Keywords;
        var space = GesSchemaPlanner.Namespace(options.Namespace, keywords);
        var others = new List<List<string>>();
        var layouts = new List<GesModelLayout>();
        foreach (var used in options.UseModels)
        {
            if (used is null) throw new GesGeneratorException(GesGeneratorException.Usage, "A used model generation is null.");
            if (used.Roots.Count == 0)
                throw new GesGeneratorException(GesGeneratorException.Usage, $"Name the model roots of the generation in '{used.Namespace}' whose models this generation uses.");
            var other = GesSchemaPlanner.Namespace(used.Namespace, keywords);
            if (swift) GesSchemaPlanner.CheckSwiftNamespace(other, used.Namespace, "used models");
            if (string.Join(".", other) == string.Join(".", space))
                throw new GesGeneratorException(
                    GesGeneratorException.NameCollision,
                    $"The used models live in the namespace of this generation ('{options.Namespace}'); each generation of a module needs a namespace of its own.");
            if (others.Exists(earlier => string.Join(".", earlier) == string.Join(".", other)))
                throw new GesGeneratorException(GesGeneratorException.Usage, $"Two used generations live in the namespace '{used.Namespace}'; each generation of a module needs a namespace of its own.");
            others.Add(other);
            layouts.Add(GesModelLayoutBuilder.Build(set, used.Roots, options.MessageSuffix));
        }

        layout.UsedModels = new List<GesSchemaUsedModels>(options.UseModels).ConvertAll(used => used.Namespace);
        GesModelLayoutBuilder.Share(layout, layouts);
        for (var index = 0; index < others.Count; index++)
        {
            var other = others[index];
            var name = options.UseModels[index].Namespace;
            // Where this namespace continues the other one, at the top level too, its next component must not take the name of
            // a type there, which the other generation declares beside it.
            var common = 0;
            while (common < other.Count && common < space.Count && other[common] == space[common]) common++;
            if (common == other.Count && common < space.Count && GesModelPlanner.TopLevel(layouts[index], swift).Contains(space[common]))
                throw new GesGeneratorException(
                    GesGeneratorException.NameCollision,
                    $"The namespace '{options.Namespace}' of this generation continues the namespace of the used models with '{space[common]}', the name of a type there.");
            // Swift names a type of the other namespace from within this one by the namespace's first component, which a type
            // of this generation must not hide; C# writes `global::`.
            if (swift && other.Count > 0)
            {
                var declared = GesModelPlanner.TopLevel(layout, swift: true);
                foreach (var type in layout.Types)
                    if (type.Shared) declared.Remove(type.Name);
                if (declared.Contains(other[0]))
                    throw new GesGeneratorException(
                        GesGeneratorException.NameCollision,
                        $"The type '{other[0]}' of this generation hides the namespace '{name}' of the used models, which its code names.");
            }
        }

        GesModelLayoutBuilder.Qualify(layout, others.ConvertAll(other => (swift ? "" : "global::") + string.Concat(other.ConvertAll(part => part + "."))));
    }

    // The manifest of split output: the options, the roots with their hashes, the parameters and the files, so that a tool
    // knows which files of the directory it owns.
    // The suffix continues a type name in C# and Swift: ASCII letters, digits and underscores.
    private static void CheckMessageSuffix(string suffix)
    {
        if (suffix is null) throw new GesGeneratorException(GesGeneratorException.Usage, "The message suffix is null; leave it empty for none.");
        foreach (var character in suffix)
            if (!(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_'))
                throw new GesGeneratorException(GesGeneratorException.Usage, $"The message suffix '{suffix}' is no identifier part; use ASCII letters, digits and underscores.");
    }

    // A message type is named with the message suffix; it must not take the name of another type of the same generation.
    private static void CheckMessageNames(GesSchemaLayout layout, List<GesPlanType> types)
    {
        var others = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in layout.Types)
            if (type.Kind != GesSchemaKind.Message) others[type.Name] = (type.Kind == GesSchemaKind.Schema ? "the schema :" : "the message set :") + type.Name;
        foreach (var (name, _) in GesSchemaPlanner.TagSets(types, "")) others.TryAdd(name, "the tag set :" + name);
        foreach (var network in layout.Networks) others.TryAdd(network.Name, "the network :" + network.Name);
        foreach (var type in layout.Types)
            if (type.Kind == GesSchemaKind.Message && others.TryGetValue(type.Name, out var other))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The message {type.Declared} is generated as the type '{type.Name}', which {other} is generated as too; give the message types a suffix with --message-suffix.");
    }

    private static string Manifest(GesSchemaGenerateOptions options, bool model, List<string> roots, Func<string, (ulong Hash, ulong? BindingHash)> hashes, List<GesLayoutParameter> parameters, List<string> files)
    {
        var json = new GesSchemaLayoutJson.Writer();
        json.BeginObject();
        json.Number("manifest", 1);
        json.String("code", model ? "model" : "wire");
        json.String("language", options.Language switch { GesSchemaLanguage.CSharp => "csharp", GesSchemaLanguage.TypeScript => "typescript", _ => "swift" });
        json.String("split", options.Split == GesSchemaSplit.Schema ? "schema" : "file");
        json.String("namespace", options.Namespace);
        json.String("access", options.Access == GesSchemaAccess.Public ? "public" : "internal");
        // Document reading includes the value conversions, so the manifest names what the files contain.
        json.Boolean("values", options.Values || options.Documents || options.Stores);
        json.Boolean("bindings", options.Bindings);
        if (options.Documents || options.Stores) json.Boolean("documents", true);
        if (options.Stores) json.Boolean("stores", true);
        json.Boolean("checkedExclusivity", options.CheckedExclusivity);
        if (options.ExtendNamespace is { } extended) json.String("extendNamespace", extended);
        if (options.SchemaSet is { } schemaSet) json.String("schemaSet", schemaSet);
        if (options.UseSchemaSet is { } useSchemaSet) json.String("useSchemaSet", useSchemaSet);
        if (options.Imports.Count > 0) json.Strings("imports", options.Imports);
        if (options.UseModels.Count > 0)
        {
            json.BeginArray("useModels");
            foreach (var used in options.UseModels)
            {
                json.BeginObject();
                json.String("namespace", used.Namespace);
                json.Strings("roots", used.Roots);
                json.EndObject();
            }

            json.EndArray();
        }

        json.BeginArray("roots");
        foreach (var root in roots)
        {
            var (hash, bindingHash) = hashes(root);
            json.BeginObject();
            json.String("name", root);
            json.String("hash", GesSchemaLayoutJson.Hex(hash));
            if (bindingHash is { } binding) json.String("bindingHash", GesSchemaLayoutJson.Hex(binding));
            json.EndObject();
        }

        json.EndArray();
        json.BeginArray("parameters");
        foreach (var parameter in parameters)
        {
            json.BeginObject();
            json.String("name", parameter.Name);
            json.String("type", parameter.Type);
            json.String("unit", parameter.Unit);
            json.String("value", parameter.Value);
            json.EndObject();
        }

        json.EndArray();
        json.Strings("files", files);
        json.EndObject();
        return json.ToString();
    }

    private static IReadOnlyList<string> Roots(GesSchemaSet set, string group, bool wire)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (group is null) throw new ArgumentNullException(nameof(group));
        var roots = new List<string>();
        foreach (var schema in set.Schemas)
            if ((wire ? schema.WireGroup : schema.ModelGroup) == group) roots.Add(set.RootName(schema));
        return roots;
    }
}
