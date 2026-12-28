// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The model messages and model message sets: a message is a record of its arguments and a Boolean per tag, a set holds its
// parameters and the carried message as a case of its members, and both convert to and from GES messages.
internal static partial class GesCSharpModelEmitter
{
    // The members that converting to and from messages adds to a model message or set.
    private static readonly string[] MessageMembers = ["ToMessage", "FromMessage", "FromMessageLenient"];

    // The members that name the one message of a model message or of a set with parameters.
    private static readonly string[] MessageIdentityMembers = ["MessageName", "ModelReader"];

    // The names a member of a set's Case cannot take: its own members and those of a subclass.
    private static readonly string[] CaseMembers = ["Case", "Selected", "From", "Value", "Equals", "GetHashCode", "ToString", "GetType"];

    // The layout restricted to schemas, which bindings and documents concern.
    internal static GesModelLayout Schemas(GesModelLayout layout)
    {
        var types = layout.Types.FindAll(type => type.Kind == GesSchemaKind.Schema);
        var plain = new GesModelLayout(layout.Roots.FindAll(root => types.Exists(type => type.Name == root)), types);
        plain.Sources.AddRange(layout.Sources);
        plain.Protocols.AddRange(layout.Protocols);
        return plain;
    }

    // The documentation, parameters and assignments of a constructor that takes fields in declared order. Optional parameters
    // end the list, so a default becomes one only where every later field has a default too; an optional argument of a message
    // or set defaults to absence.
    private static (List<string> Documentation, List<string> Parameters, List<string> Assignments) Constructor(GesModelLayout layout, List<GesModelPlanField> fields, List<int> order, bool absent)
    {
        bool Absent(GesModelPlanField field) => absent && field.Field.Optional && field.Field.Default is null;
        var trailing = fields.Count;
        while (trailing > 0 && (fields[trailing - 1].Field.Default is not null || Absent(fields[trailing - 1]))) trailing--;
        // A record default, an empty typed List or a date and time default is no constant, so a trailing parameter of one is null for it; free
        // data is a struct whose default value is empty.
        bool RecordDefault(int index) => index >= trailing
            && (fields[index].Field.Default is { Kind: GesSchemaDefaultKind.Record or GesSchemaDefaultKind.Empty } || GesModelPlanner.Fill(fields[index].Value, fields[index].Field.Default)
                || (fields[index].Value.Kind == GesModelKind.Temporal && fields[index].Field.Default is { Kind: GesSchemaDefaultKind.Text }))
            && !IsData(fields[index].Value);
        var documentation = new List<string>();
        var parameters = new List<string>();
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var note = GesModelPlanner.Sibling(fields, field) is { } named ? $"; null takes <c>{fields[named].Field.Name}</c>" : RecordDefault(index) ? "; null takes its default" : "";
            documentation.Add($"/// <param name=\"{GesSchemaPlanner.Camel(field.Base)}\">The {(field.Tag ? "tag" : "field")} <c>{field.Field.Name}</c>{note}.</param>");
            var optional = index >= trailing;
            parameters.Add(GesModelPlanner.Sibling(fields, field) is null && !RecordDefault(index)
                ? $"{Type(field.Value)} {Parameter(field.Base)}{(!optional ? "" : Absent(field) ? " = null" : " = " + Native(layout, field.Value, field.Field.Default!))}"
                : $"{Plain(field.Value)}? {Parameter(field.Base)}{(optional ? " = null" : "")}");
        }

        var assignments = new List<string>();
        foreach (var index in order)
        {
            var field = fields[index];
            var fallback = GesModelPlanner.Sibling(fields, field) is { } named ? " ?? " + fields[named].Base : RecordDefault(index) ? " ?? " + Native(layout, field.Value, field.Field.Default!) : "";
            assignments.Add($"{field.Base} = {Parameter(field.Base)}{fallback};");
        }

        return (documentation, parameters, assignments);
    }

    // The message a model names as an IGesMessageModel, under its declared name, and the reader by which generic code reads
    // the model back.
    private static void MessageIdentity(GesSchemaPlanner.Code code, GesModelType type)
    {
        code.Blank();
        code.Line($"/// <summary>The name of the message <c>{type.Declared}</c>, which its GES message has.</summary>");
        code.Line($"public const string MessageName = {GesSchemaPlanner.Literal(type.Declared, false)};");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("string IGesMessageModel.MessageName => MessageName;");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("ulong IGesMessageModel.SchemaHash => SchemaHash;");
        ModelReader(code, type.Name, "GesMessageModelReader", "GameEventScriptMessage message", "FromMessage(message)", "GES messages");
    }

    // ToMessage, FromMessage and FromMessageLenient of a model message or set.
    private static void MessageConversions(GesSchemaPlanner.Code code, GesModelType type, string values, string schemas)
    {
        var what = type.Kind == GesSchemaKind.Messages ? "message set" : "message";
        code.Blank();
        code.Line(type.Kind == GesSchemaKind.Messages && type.Fields.Count > 0
            ? $"/// <summary>Converts the set into its GES message <c>{type.Declared}</c>: its parameters, then the carried message as <c>message</c>.</summary>"
            : type.Kind == GesSchemaKind.Messages
                ? "/// <summary>Converts the set into the GES message it carries.</summary>"
                : "/// <summary>Converts the record into its GES message: its arguments in declared order and the tags that are true.</summary>");
        code.Line("/// <returns>The message.</returns>");
        code.Line($"public GameEventScriptMessage ToMessage() => {values}.Message(this);");
        code.Blank();
        code.Line($"/// <summary>Reads a GES message of the {what} <c>{type.Declared}</c> as <see cref=\"GesSchemaValues\"/> encodes it: every argument in");
        code.Line("/// declared order with its label.</summary>");
        code.Line("/// <param name=\"message\">The message.</param>");
        code.Line($"/// <returns>The {(type.Kind == GesSchemaKind.Messages ? "set" : "record")}.</returns>");
        code.Line("/// <exception cref=\"GesWireException\">The message does not convert, with the code and path of the value path; another message is");
        code.Line("/// <c>wire.typeMismatch</c> at the empty path.</exception>");
        code.Line($"public static {type.Name} FromMessage(GameEventScriptMessage message) => {values}.Read{type.Name}Message(message ?? throw new global::System.ArgumentNullException(nameof(message)), \"\");");
        code.Blank();
        code.Line($"/// <summary>Reads a GES message of the {what} <c>{type.Declared}</c> after completing it with the lenient read: arguments it");
        code.Line("/// leaves out take their defaults or absence.</summary>");
        code.Line("/// <param name=\"message\">The message.</param>");
        code.Line($"/// <returns>The {(type.Kind == GesSchemaKind.Messages ? "set" : "record")}.</returns>");
        code.Line("/// <exception cref=\"GesWireException\">The message does not convert, with the code and path of the value path.</exception>");
        code.Line("/// <exception cref=\"GesSchemaException\">The runtime no longer parses the embedded schema sources.</exception>");
        code.Line($"public static {type.Name} FromMessageLenient(GameEventScriptMessage message) => FromMessage(GesSchemaValues.CompleteMessage({schemas}.{type.Name}, message ?? throw new global::System.ArgumentNullException(nameof(message))));");
    }

    // The model of a message set: its parameters, the carried message as a case of its members and its conversions.
    private static void MessageSet(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, string access, string support, string qualifier, string values, string schemas)
    {
        var fields = GesModelPlanner.Fields(type);
        var names = new List<(string, string)> { (type.Name, "the type itself") };
        foreach (var reserved in Reserved) names.Add((reserved, "the inherited member " + reserved));
        names.Add(("SchemaHash", "the generated member SchemaHash"));
        foreach (var reserved in MessageMembers) names.Add((reserved, "the generated member " + reserved));
        // A set without parameters is the message it carries and has no name of its own.
        if (fields.Count > 0)
            foreach (var reserved in MessageIdentityMembers) names.Add((reserved, "the generated member " + reserved));
        names.Add(("Message", "the generated member Message"));
        names.Add(("Case", GesSchemaPlanner.NestedTypeOrigin + "Case"));
        names.Add(("Member", GesSchemaPlanner.NestedTypeOrigin + "Member"));
        foreach (var field in fields)
        {
            names.Add((field.Base, "the parameter " + field.Field.Name));
            Nested(field.Value, names, field.Field.Name);
        }

        GesSchemaPlanner.Unique(type.Name, names, GesModelPlanner.TopLevel(layout, swift: false));
        var cases = new List<(string, string)>();
        foreach (var reserved in CaseMembers) cases.Add((reserved, "the generated member " + reserved));
        foreach (var member in type.Members) cases.Add((member, "the case of the member " + member));
        GesSchemaPlanner.Unique(type.Name + ".Case", cases);

        var order = GesModelPlanner.ReadOrder(fields);
        code.Line($"/// <summary>The model of the message set <c>{type.Name}</c>: {(fields.Count > 0 ? "its parameters and " : "")}the message it carries, a plain value that is never");
        code.Line("/// encoded and compares by value.</summary>");
        code.Line($"{access} sealed class {type.Name} : IEquatable<{type.Name}>{(fields.Count > 0 ? ", IGesMessageModel" : "")}");
        code.Open("{");
        code.Line($"/// <summary>The hash of the message set <c>{type.Name}</c>, which wire code of it carries too; a test that compares it notices stale generated code.</summary>");
        code.Line($"public const ulong SchemaHash = 0x{GesSchemaLayoutJson.Hex(type.Hash)}UL;");
        if (fields.Count > 0) MessageIdentity(code, type);
        code.Blank();
        code.Line($"/// <summary>Creates a set that carries a message{(fields.Count > 0 ? ", with its parameters" : "")}.</summary>");
        code.Line("/// <param name=\"message\">The carried message.</param>");
        var (documentation, parameters, assignments) = Constructor(layout, fields, order, true);
        foreach (var line in documentation) code.Line(line.Replace("The field <c>", "The parameter <c>"));
        parameters.Insert(0, "Case message");
        code.Line($"public {type.Name}({string.Join(", ", parameters)})");
        code.Open("{");
        code.Line("Message = message ?? throw new global::System.ArgumentNullException(\"message\");");
        foreach (var line in assignments) code.Line(line);
        code.Close();
        code.Blank();
        code.Line("/// <summary>The carried message.</summary>");
        code.Line("public Case Message { get; set; }");
        foreach (var field in fields)
        {
            code.Blank();
            code.Line($"/// <summary><c>{Escape(field.Field.Name + ": " + GesModelPlanner.Describe(layout, field.Field))}</c></summary>");
            code.Line($"public {Type(field.Value)} {field.Base} {{ get; set; }}");
        }

        code.Blank();
        code.Line("/// <summary>Compares the carried message and every parameter by value.</summary>");
        code.Line("/// <param name=\"other\">The other set.</param>");
        code.Line("/// <returns>Whether both hold equal values.</returns>");
        code.Line($"public bool Equals({type.Name}? other)");
        code.Open("{");
        code.Line("if (other is null) return false;");
        code.Line("if (ReferenceEquals(this, other)) return true;");
        code.Line("return Message.Equals(other.Message)" + (fields.Count == 0 ? ";" : ""));
        for (var index = 0; index < fields.Count; index++)
            code.Line("    && " + Equal(fields[index].Value, fields[index].Base, "other." + fields[index].Base, support) + (index == fields.Count - 1 ? ";" : ""));
        code.Close();
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line($"public override bool Equals(object? obj) => obj is {type.Name} other && Equals(other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public override int GetHashCode()");
        code.Open("{");
        code.Line("unchecked");
        code.Open("{");
        code.Line("var hash = (17 * 31) + Message.GetHashCode();");
        foreach (var field in fields) code.Line($"hash = (hash * 31) + {Hash(field.Value, field.Base, support)};");
        code.Line("return hash;");
        code.Close();
        code.Close();
        code.Blank();
        Operators(code, type.Name, "set");
        MessageConversions(code, type, values, schemas);
        code.Blank();
        TagEnum(code, "Member", type.Members, "public", "/// <summary>The members of the set, in declared order.</summary>");
        code.Blank();
        Case(code, layout, type, qualifier);
        foreach (var field in fields) Declarations(code, field.Value, support, qualifier);
        code.Close();
    }

    // The carried message of a set: an abstract class with a sealed subclass per member and the conversions from the cases of
    // other sets that share members.
    private static void Case(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, string qualifier)
    {
        code.Line("/// <summary>The message a set carries: one sealed subclass per member, holding the member's model.</summary>");
        code.Line("public abstract class Case : IEquatable<Case>");
        code.Open("{");
        code.Line("private protected Case()");
        code.Open("{");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Gets the member the case holds.</summary>");
        code.Line("public abstract Member Selected { get; }");
        code.Blank();
        code.Line("/// <summary>Compares the member and its message by value.</summary>");
        code.Line("/// <param name=\"other\">The other case.</param>");
        code.Line("/// <returns>Whether both hold the same member with an equal message.</returns>");
        code.Line("public abstract bool Equals(Case? other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public override bool Equals(object? obj) => obj is Case other && Equals(other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public abstract override int GetHashCode();");
        code.Blank();
        Operators(code, "Case", "case");
        foreach (var other in layout.Types)
        {
            if (other.Kind != GesSchemaKind.Messages || other == type) continue;
            var shared = other.Members.FindAll(type.Members.Contains);
            if (shared.Count == 0) continue;
            var source = qualifier + other.Name + ".Case";
            code.Blank();
            code.Line($"/// <summary>Takes the message of a case of <see cref=\"{source}\"/> when this set has it as a member.</summary>");
            code.Line("/// <param name=\"other\">The other case.</param>");
            code.Line("/// <returns>The case of the same message, or null when this set has no such member.</returns>");
            code.Line($"public static Case? From({source} other) => other switch");
            code.Open("{");
            foreach (var member in shared) code.Line($"{source}.{member} held => new {member}(held.Value),");
            code.Line("_ => null");
            code.Close("};");
        }

        for (var index = 0; index < type.Members.Count; index++)
        {
            var member = type.Members[index];
            var model = qualifier + layout.MemberType(member);
            code.Blank();
            code.Line($"/// <summary>The message <c>{member}</c>.</summary>");
            code.Line($"public sealed class {member} : Case");
            code.Open("{");
            code.Line("/// <summary>Holds a message.</summary>");
            code.Line("/// <param name=\"value\">The message.</param>");
            code.Line($"public {member}({model} value)");
            code.Open("{");
            code.Line("Value = value ?? throw new global::System.ArgumentNullException(nameof(value));");
            code.Close();
            code.Blank();
            code.Line("/// <summary>Gets the message.</summary>");
            code.Line($"public {model} Value {{ get; }}");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line($"public override Member Selected => Member.{GesSchemaPlanner.Pascal(member)};");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line($"public override bool Equals(Case? other) => other is {member} held && Value.Equals(held.Value);");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line($"public override int GetHashCode() => unchecked(({index.ToString(CultureInfo.InvariantCulture)} * 31) + Value.GetHashCode());");
            code.Close();
        }

        code.Close();
    }

    // The values class's conversion of a model message to and from a GES message. The message binds its values to a signature
    // and tags checked once, and passes each record argument as a lazy Record (specs/Schemas.md#lazy-model-values).
    private static void MessageValues(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, List<GesModelPlanField> fields, string record, string qualifier, string support, HashSet<string> lazy)
    {
        var arguments = fields.FindAll(field => !field.Tag);
        var tags = fields.FindAll(field => field.Tag);
        code.Blank();
        Signature(code, type, arguments.ConvertAll(field => field.Field.Unlabeled ? "_" : field.Field.Name));
        foreach (var tag in tags)
            code.Line($"private static readonly GesMessageTags {type.Name}__Tag{GesSchemaPlanner.Pascal(tag.Field.Name)} = GesMessageTags.Create({GesSchemaPlanner.Literal(tag.Field.Name, false)});");
        code.Blank();
        code.Line($"internal static GameEventScriptMessage Message({record} record)");
        code.Open("{");
        var values = new List<string>();
        for (var index = 0; index < arguments.Count; index++) values.Add(Argument(arguments[index], type.Name, "record", index, qualifier, support, lazy, layout));
        if (tags.Count == 0) code.Line($"return {type.Name}__Signature.CreateMessage({Values(values)}, GesMessageTags.Empty)!;");
        else
        {
            code.Line("var tags = GesMessageTags.Empty;");
            foreach (var tag in tags) code.Line($"if (record.{tag.Base}) tags = AddTag(tags, {type.Name}__Tag{GesSchemaPlanner.Pascal(tag.Field.Name)});");
            code.Line($"return {type.Name}__Signature.CreateMessage({Values(values)}, tags)!;");
        }

        code.Close();
        code.Blank();
        // The arguments in declared order with their labels and only declared tags, as encoding a message requires, read as the
        // Record of the model's fields.
        code.Line($"internal static {record} Read{type.Name}Message(GameEventScriptMessage message, string path)");
        code.Open("{");
        code.Line($"if (message.Name != {GesSchemaPlanner.Literal(type.Declared, false)}) throw new GesWireException(GesWireException.TypeMismatch, path);");
        if (tags.Count == 0) code.Line("if (message.Tags.Count > 0) throw new GesWireException(GesWireException.UnknownTag, path);");
        else
        {
            code.Line("foreach (var tag in message.Tags)");
            code.Line($"    if ({string.Join(" && ", tags.ConvertAll(tag => "tag != " + GesSchemaPlanner.Literal(tag.Field.Name, false)))}) throw new GesWireException(GesWireException.UnknownTag, path);");
        }

        code.Line($"var values = new GesValue[{Depth(fields.Count)}];");
        Arguments(code, arguments);
        code.Line($"if (message.Arguments.Count != {Depth(arguments.Count)}) throw new GesWireException(GesWireException.TypeMismatch, path);");
        for (var index = 0; index < tags.Count; index++)
            code.Line($"values[{Depth(arguments.Count + index)}] = GesValue.GesBoolean(HasTag(message, {GesSchemaPlanner.Literal(tags[index].Field.Name, false)}));");
        code.Line($"return Read{type.Name}(GesValue.GesRecord({GesSchemaPlanner.Literal(type.Declared, false)}, {type.Name}Fields, values), path);");
        code.Close();
    }

    // The signature of a model message or set envelope, checked once.
    private static void Signature(GesSchemaPlanner.Code code, GesModelType type, List<string> labels)
    {
        var parameters = labels.Count == 0 ? "global::System.Array.Empty<string>()" : $"new[] {{ {string.Join(", ", labels.ConvertAll(label => GesSchemaPlanner.Literal(label, false)))} }}";
        code.Line($"private static readonly GesMessageSignature {type.Name}__Signature = GesMessageSignature.Create({GesSchemaPlanner.Literal(type.Declared, false)}, {parameters});");
    }

    // The values of a message in one array, which the signature copies.
    private static string Values(List<string> values)
        => values.Count == 0 ? "global::System.Array.Empty<GesValue>()" : $"new GesValue[] {{ {string.Join(", ", values)} }}";

    // The value of an argument or parameter, as a lazy Record's source holds a field.
    private static string Argument(GesModelPlanField field, string owner, string holder, int index, string qualifier, string support, HashSet<string> lazy, GesModelLayout layout)
        => LazyEncode(field.Value, owner, holder + "." + field.Base, qualifier, support, "value" + Depth(index) + "_", lazy, layout);

    // Whether a value holds a record of a lazy schema directly, optionally or as the element of a List at any depth.
    private static bool HoldsLazy(GesModelPlanValue value, HashSet<string> lazy) => value.Kind switch
    {
        GesModelKind.Schema => lazy.Contains(value.Model.Schema),
        GesModelKind.List => HoldsLazy(value.Element!, lazy),
        _ => false,
    };

    // The value of a field of a lazy Record's source or of an argument (specs/Schemas.md#lazy-model-values): every record of a
    // lazy schema that it holds directly, optionally or as the element of a List at any depth as a lazy Record over a snapshot
    // of that record, through the schema's LazyValue when a computed field or a Nothing entry may need the eager Record; every
    // other value, Maps, unions and handle maps of records included, as its eager value.
    private static string LazyEncode(GesModelPlanValue value, string owner, string expression, string qualifier, string support, string pattern, HashSet<string> lazy, GesModelLayout layout,
        int depth = 0, bool nullable = true)
    {
        if (!HoldsLazy(value, lazy)) return Encode(value, owner, expression, qualifier, support, depth, nullable, plain: true, pattern: pattern, stored: "false");
        var at = Depth(depth);
        if (nullable && value.Nullable)
            return $"{expression} is {{ }} {pattern}{at} ? {LazyEncode(value, owner, pattern + at, qualifier, support, pattern, lazy, layout, depth + 1, false)} : GesValue.GesNothing()";
        if (value.Kind == GesModelKind.List)
            return $"{support}.List({expression}, x{at} => {LazyEncode(value.Element!, owner, "x" + at, qualifier, support, pattern, lazy, layout, depth + 1)})";
        return layout.Type(value.Model.Schema) is var schema && (schema.Open || GesModelPlanner.ChecksLazy(schema)) ? $"LazyValue({expression})" : $"GesValue.GesRecord(new {value.Model.Schema}__Source({expression}))";
    }

    // The value that a record's ToGesValue gives: a lazy Record over a snapshot of the record, or, when a computed field gives
    // nothing, the eager Record, which keeps that field as a Nothing entry that a lazy Record cannot hold; also the eager
    // Record with the added fields of an open schema, which the shape of a lazy Record does not have.
    private static void Lazy(GesSchemaPlanner.Code code, GesModelType type, string record, string source)
    {
        if (!GesModelPlanner.ChecksLazy(type))
        {
            code.Line(type.Open
                ? $"internal static GesValue LazyValue({record} record) => record.AddedFields.Length == 0 ? GesValue.GesRecord(new {source}(record)) : Value(record, false);"
                : $"internal static GesValue LazyValue({record} record) => GesValue.GesRecord(new {source}(record));");
            code.Blank();
            return;
        }

        code.Line($"internal static GesValue LazyValue({record} record)");
        code.Open("{");
        if (type.Open) code.Line("if (record.AddedFields.Length > 0) return Value(record, false);");
        code.Line($"var source = new {source}(record);");
        code.Line("return source.Complete ? GesValue.GesRecord(source) : Value(record, false);");
        code.Close();
        code.Blank();
    }

    // The source of a schema's lazy Records: an immutable snapshot of a record taken when its value or a message is built, never
    // the mutable record itself. Booleans, numbers and closed tags keep their native values and convert on each read; every
    // other field converts once with the snapshot, a nested record of a lazy schema into its own lazy Record over a snapshot of
    // it, and the computed fields are evaluated once with it. The shape is made once for the schema.
    private static void Source(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, List<GesModelPlanField> fields, string record, string source, string keys, string qualifier,
        string support, GesComputedEmitter computed, HashSet<string> lazy)
    {
        var kinds = fields.ConvertAll(field => "GesRecordFieldKind." + GesModelPlanner.SourceKindName(field.Value));
        foreach (var field in type.Computed) kinds.Add("GesRecordFieldKind." + GesModelPlanner.ComputedKindName(field));
        code.Line("// A lazy Record of the schema: a snapshot of the record taken when its value or a message is built, whose Booleans,");
        code.Line(type.Computed.Length == 0
            ? "// numbers and closed tags convert on each read and whose other fields convert once with it."
            : "// numbers and closed tags convert on each read and whose other fields and computed fields convert once with it.");
        code.Line($"private sealed class {source} : IGesRecordSource");
        code.Open("{");
        code.Line($"private static readonly GesRecordShape RecordShape = new GesRecordShape({GesSchemaPlanner.Literal(type.Declared, false)}, {keys}, new GesRecordFieldKind[] {{ {string.Join(", ", kinds)} }});");
        code.Blank();
        for (var index = 0; index < fields.Count; index++)
            code.Line(GesModelPlanner.SourceKind(fields[index].Value) == GesModelPlanner.SourceField.Scalar
                ? $"internal readonly {Type(fields[index].Value, qualifier, type.Name)} Field{Depth(index)};"
                : $"internal readonly GesValue Value{Depth(index)};");
        for (var index = 0; index < type.Computed.Length; index++) code.Line($"private readonly GesValue Computed{Depth(index)};");
        if (fields.Count + type.Computed.Length > 0) code.Blank();
        code.Line($"internal {source}({record} record)");
        code.Open("{");
        var required = type.Computed.Length;
        var present = new List<string>();
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var at = Depth(index);
            if (GesModelPlanner.SourceKind(field.Value) == GesModelPlanner.SourceField.Scalar)
            {
                code.Line($"Field{at} = record.{field.Base};");
                if (field.Value.Nullable) present.Add($"(Field{at}.HasValue ? 1 : 0)");
                else required++;
            }
            else
            {
                code.Line($"Value{at} = {LazyEncode(field.Value, type.Name, "record." + field.Base, qualifier, support, "value" + at + "_", lazy, layout)};");
                present.Add($"({Absent("Value" + at, field.Value.TakesFailure)} ? 0 : 1)");
            }
        }

        for (var index = 0; index < type.Computed.Length; index++)
        {
            var field = type.Computed[index];
            var unit = UnitName(field.Kind == GesSchemaTypeKind.Quantity || field.IsSpatial ? field.Unit.ToTypeName() : "none");
            code.Line($"Computed{Depth(index)} = {computed.HelperName}.ToGesValue({computed.ValueOf("record", type.Name, field)}, {unit});");
        }

        present.Insert(0, Depth(required));
        code.Line($"PresentFieldCount = {string.Join(" + ", present)};");
        code.Close();
        code.Blank();
        if (GesModelPlanner.ChecksLazy(type))
        {
            code.Line("// Whether every field that the Record keeps gives a value; the record's value is the eager Record otherwise.");
            var complete = new List<string>();
            foreach (var index in GesModelPlanner.NothingEntries(type, fields))
                complete.Add(GesModelPlanner.SourceKind(fields[index].Value) == GesModelPlanner.SourceField.Scalar ? $"Field{Depth(index)}.HasValue" : fields[index].Value.TakesFailure ? $"!({Absent("Value" + Depth(index), true)})" : $"!Value{Depth(index)}.IsNothing");
            for (var index = 0; index < type.Computed.Length; index++) complete.Add($"!Computed{Depth(index)}.IsNothing");
            code.Line($"internal bool Complete => {string.Join(" && ", complete)};");
            code.Blank();
        }

        code.Line("public GesRecordShape Shape => RecordShape;");
        code.Blank();
        code.Line("public int PresentFieldCount { get; }");
        code.Blank();
        code.Line("public GesValue Field(int index) => index switch");
        code.Open("{");
        for (var index = 0; index < fields.Count; index++)
        {
            var at = Depth(index);
            code.Line(GesModelPlanner.SourceKind(fields[index].Value) == GesModelPlanner.SourceField.Scalar
                ? $"{at} => {Encode(fields[index].Value, type.Name, "Field" + at, qualifier, support, plain: true, pattern: "v" + at + "_")},"
                : $"{at} => Value{at},");
        }

        for (var index = 0; index < type.Computed.Length; index++) code.Line($"{Depth(fields.Count + index)} => Computed{Depth(index)},");
        code.Line("_ => GesValue.GesNothing(),");
        code.Close("};");
        code.Close();
        code.Blank();
    }

    // The record of a lazy Record that a message of this file passed: a new record of the snapshot's fields, without reading a
    // map, as C# records are mutable; false when a held value does not convert, so that the caller reads the Record instead.
    private static void SourceDecoder(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields, string record, string source, string qualifier, string support)
    {
        code.Blank();
        code.Line($"private static bool Decode{type.Name}({source} source, out {record} result)");
        code.Open("{");
        code.Line(type.Packed is null ? "result = null!;" : "result = default;");
        var conditions = new List<string>();
        var arguments = new List<string>();
        for (var index = 0; index < fields.Count; index++)
        {
            var at = Depth(index);
            if (GesModelPlanner.SourceKind(fields[index].Value) == GesModelPlanner.SourceField.Scalar) arguments.Add("source.Field" + at);
            else
            {
                conditions.Add("!" + Decode(fields[index].Value, type.Name, "source.Value" + at, "out var field" + at, qualifier, support));
                arguments.Add("field" + at);
            }
        }

        for (var index = 0; index < conditions.Count; index++)
            code.Line((index == 0 ? "if (" : "    || ") + conditions[index] + (index == conditions.Count - 1 ? ") return false;" : ""));
        code.Line($"result = new {record}({string.Join(", ", arguments)});");
        foreach (var index in GesModelPlanner.Kept(fields)) code.Line($"result.{fields[index].Base} = {arguments[index]};");
        code.Line("return true;");
        code.Close();
    }

    // Takes the arguments of a message into `values`, each with its declared label at its index.
    private static void Arguments(GesSchemaPlanner.Code code, List<GesModelPlanField> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            var field = arguments[index];
            var at = Depth(index);
            var path = $"Path(path, {GesSchemaPlanner.Literal(field.Field.Name, false)})";
            code.Line($"if (message.Arguments.Count <= {at}) throw new GesWireException(GesWireException.MissingField, {path});");
            code.Line($"if (message.Arguments.NameAt({at}) != {GesSchemaPlanner.Literal(field.Field.Unlabeled ? "_" : field.Field.Name, false)}) throw new GesWireException(GesWireException.TypeMismatch, {path});");
            code.Line($"values[{at}] = message.Arguments.ValueAt({at});");
        }
    }

    // The values class's conversion of a model set to and from the GES message it carries or its envelope.
    private static void SetValues(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, List<GesModelPlanField> fields, string record, string qualifier, string support, HashSet<string> lazy)
    {
        code.Blank();
        if (fields.Count > 0)
        {
            var labels = fields.ConvertAll(field => field.Field.Unlabeled ? "_" : field.Field.Name);
            labels.Add("message");
            Signature(code, type, labels);
            code.Blank();
        }

        code.Line($"internal static GameEventScriptMessage Message({record} set)");
        code.Open("{");
        code.Line("var carried = set.Message switch");
        code.Open("{");
        foreach (var member in type.Members) code.Line($"{record}.Case.{member} held => Message(held.Value),");
        code.Line("_ => throw new global::System.ArgumentException(\"The set carries no message.\", nameof(set))");
        code.Close("};");
        if (fields.Count == 0) code.Line("return carried;");
        else
        {
            var values = new List<string>();
            for (var index = 0; index < fields.Count; index++) values.Add(Argument(fields[index], type.Name, "set", index, qualifier, support, lazy, layout));
            values.Add("GesValue.GesMessage(carried)");
            code.Line($"return {type.Name}__Signature.CreateMessage({Values(values)}, GesMessageTags.Empty)!;");
        }

        code.Close();
        code.Blank();
        code.Line($"internal static {record} Read{type.Name}Message(GameEventScriptMessage message, string path)");
        code.Open("{");
        if (fields.Count == 0) code.Line($"return new {record}(Read{type.Name}Case(message, path));");
        else
        {
            // The envelope: the parameters in declared order, then the carried message as `message`.
            code.Line($"if (message.Name != {GesSchemaPlanner.Literal(type.Declared, false)}) throw new GesWireException(GesWireException.TypeMismatch, path);");
            // The envelope carries no tags of its own; the carried message keeps its tags.
            code.Line("if (message.Tags.Count > 0) throw new GesWireException(GesWireException.UnknownTag, path);");
            code.Line("var last = message.Arguments.Count - 1;");
            code.Line("if (last < 0 || message.Arguments.NameAt(last) != \"message\")");
            code.Open("{");
            code.Line("for (var index = 0; index < message.Arguments.Count; index++)");
            code.Line("    if (message.Arguments.NameAt(index) == \"message\") throw new GesWireException(GesWireException.TypeMismatch, Path(path, \"message\"));");
            code.Line("throw new GesWireException(GesWireException.MissingField, Path(path, \"message\"));");
            code.Close();
            code.Line("var carried = message.Arguments.ValueAt(last).Message ?? throw new GesWireException(GesWireException.TypeMismatch, Path(path, \"message\"));");
            code.Line($"var values = new GesValue[{Depth(fields.Count)}];");
            for (var index = 0; index < fields.Count; index++)
            {
                var field = fields[index];
                var path = $"Path(path, {GesSchemaPlanner.Literal(field.Field.Name, false)})";
                code.Line($"if (last <= {Depth(index)}) throw new GesWireException(GesWireException.MissingField, {path});");
                code.Line($"if (message.Arguments.NameAt({Depth(index)}) != {GesSchemaPlanner.Literal(field.Field.Unlabeled ? "_" : field.Field.Name, false)}) throw new GesWireException(GesWireException.TypeMismatch, {path});");
                code.Line($"values[{Depth(index)}] = message.Arguments.ValueAt({Depth(index)});");
            }

            code.Line($"if (last != {Depth(fields.Count)}) throw new GesWireException(GesWireException.TypeMismatch, path);");
            code.Line($"var held = Read{type.Name}Case(carried, Path(path, \"message\"));");
            code.Line($"return Read{type.Name}(GesValue.GesRecord({GesSchemaPlanner.Literal(type.Declared, false)}, {type.Name}Fields, values), path, held);");
        }

        code.Close();
        code.Blank();
        code.Line($"private static {record}.Case Read{type.Name}Case(GameEventScriptMessage message, string path)");
        code.Open("{");
        code.Line("switch (message.Name)");
        code.Open("{");
        foreach (var member in type.Members)
        {
            code.Line($"case {GesSchemaPlanner.Literal(member, false)}:");
            code.Line($"    return new {record}.Case.{member}(Read{layout.MemberType(member)}Message(message, path));");
        }

        code.Line("default:");
        code.Line("    throw new GesWireException(GesWireException.TypeMismatch, path);");
        code.Close();
        code.Close();
    }

    // The helpers of the values class that model messages and sets use.
    private static void MessageHelpers(GesSchemaPlanner.Code code, bool tags)
    {
        code.Blank();
        code.Line("private static bool HasTag(GameEventScriptMessage message, string tag)");
        code.Open("{");
        code.Line("foreach (var candidate in message.Tags)");
        code.Line("    if (candidate == tag) return true;");
        code.Line("return false;");
        code.Close();
        if (!tags) return;
        code.Blank();
        code.Line("// The tags of a message with one more of its declared tags, each checked once.");
        code.Line("private static GesMessageTags AddTag(GesMessageTags tags, GesMessageTags tag)");
        code.Open("{");
        code.Line("if (tags.Count == 0) return tag;");
        code.Line("var merged = new List<string>(tags);");
        code.Line("merged.AddRange(tag);");
        code.Line("return GesMessageTags.Create(merged);");
        code.Close();
    }

    // The schemas of the model messages and sets, which the lenient read completes messages against without binding them.
    private static void SchemasHolder(GesSchemaPlanner.Code code, GesModelLayout layout, string holder, GesSchemaSetReference? schemaSet)
    {
        var types = layout.Types.FindAll(type => type.Kind != GesSchemaKind.Schema);
        code.Line("/// <summary>The schemas of the model messages and sets of this file, which the lenient read completes messages against.</summary>");
        code.Line($"internal static class {holder}");
        code.Open("{");
        foreach (var type in types) code.Line($"private static GesSchema? __{type.Name};");
        if (schemaSet is null)
        {
            code.Line("private static GesSchemaSet? __set;");
            code.Blank();
            code.Line($"private static GesSchemaSet __schemas => {GesSchemaPlanner.ParseOnce(layout.Builtin)}");
            code.Indent();
            for (var index = 0; index < layout.Sources.Count; index++)
            {
                var source = layout.Sources[index];
                code.Line($"new GesSchemaSource({GesSchemaPlanner.Literal(source.Name, false)}, string.Join(\"\\n\", new[]");
                code.Open("{");
                foreach (var line in source.Text.Split('\n')) code.Line(GesSchemaPlanner.Literal(line, false) + ",");
                code.Close(index + 1 < layout.Sources.Count ? "}))," : GesSchemaPlanner.ParseOnceEnd);
            }

            code.Dedent();
        }

        var set = schemaSet is null ? "__schemas" : schemaSet.Qualified + ".Set";
        foreach (var type in types)
        {
            code.Blank();
            code.Line($"internal static GesSchema {type.Name} => {GesSchemaPlanner.Once("__" + type.Name, $"{set}.Schema({GesSchemaPlanner.Literal(type.Lookup, false)})")};");
        }

        code.Close();
    }
}
