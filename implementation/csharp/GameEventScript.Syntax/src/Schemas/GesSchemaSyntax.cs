// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

internal enum GesSchemaFieldMarker : byte
{
    None,
    Optional,
    Key
}

// How a handle type names its objects: by its own id, as part of a root it is attached to, keyed by a root with its own source,
// or as the leases on a root's entries, a keyed type without part, version and policies.
internal enum GesSchemaHandleForm : byte
{
    Plain,
    Attached,
    Keyed,
    Lease
}

internal enum GesSchemaDeclarationKind : byte
{
    // A broken declaration whose keyword was not read.
    None,
    Constant,
    Parameter,
    Schema,
    Message,
    Messages,
    TagSet,
    Network,
    Handle,
    Projection,
    Union,
    Extension,
    External,
    Extend,
    Imports
}

internal enum GesSchemaRouteClass : byte
{
    Reliable,
    Latest,
    Bulk
}

// One route of a network: `client sends :Root reliable`, `client sends Move reliable` or
// `server publishes :Root latest at most every 200ms`.
internal sealed class GesSchemaRouteSyntax
{
    internal bool Server { get; init; }

    internal bool Publishes { get; init; }

    internal string Root { get; init; } = "";

    // The root is a message, written without a colon; otherwise a schema or message set.
    internal bool IsMessage { get; init; }

    internal int RootOffset { get; init; }

    internal GesSchemaRouteClass Class { get; init; }

    internal int ClassOffset { get; init; }

    // The interval of `at most every`, a literal or a constant; null without one.
    internal GesSchemaValueSyntax? Rate { get; init; }

    // `server owns @Target`: Root names the handle type, and the route has no class or rate.
    internal bool Owns { get; init; }

    // `client subscribes @Target`: Root names the handle type, and the route has no class, rate or other part.
    internal bool Subscribes { get; init; }

    // The projection of `client subscribes @Target(:P)`, without `:`; empty without one.
    internal string Projection { get; init; } = "";

    internal int ProjectionOffset { get; init; }

    // The lines of an `owns` route in declared order: those of its block, or the one view of a route without a block.
    internal GesSchemaOwnsLineSyntax[] Lines { get; init; } = [];

    // Whether the `owns` route is written with a block.
    internal bool Block { get; init; }

    internal int Offset { get; init; }
}

// One line of an `owns` block, `as @Unit|:UnitPublic` or `attached @Part` with its clauses, or the view of a route without a
// block, whose full state has no name.
internal sealed class GesSchemaOwnsLineSyntax
{
    // `attached @Part`, a type attached to the owned root; otherwise a view of the owned type.
    internal bool Attached { get; init; }

    // The handle type after `as @` or `attached @`, without `@`; empty for a projection and the route without a block.
    internal string Handle { get; init; } = "";

    // The projection after `as :`, which the other side reads, without `:`; empty for the full state.
    internal string Projection { get; init; } = "";

    // Where the handle type or the projection stands.
    internal int NameOffset { get; init; }

    // `sending state`: the owner sends the state its party reads with each handle.
    internal bool SendingState { get; init; }

    // The side of `accepting changes from client|server`, whose change requests the owner takes; empty without one.
    internal string ChangesFrom { get; init; } = "";

    internal int ChangesOffset { get; init; }

    // The rule of `accepting changes from client where rule` and where `where` starts; null without one.
    internal GesSchemaExpressionSyntax? ChangeRule { get; init; }

    internal int ChangeRuleOffset { get; init; }

    // The rule of `visible where rule`, which decides per entry and party whether the owner shows an entry to the other side,
    // and where `visible` starts; null without one.
    internal GesSchemaExpressionSyntax? Visibility { get; init; }

    internal int VisibilityOffset { get; init; }

    internal int Offset { get; init; }
}

// A party value of a network, `party viewer: @Profile`: a value the embedding sets per connection, which visibility rules read as
// `party.viewer`.
internal sealed class GesSchemaPartySyntax
{
    internal string Name { get; init; } = "";

    internal GesSchemaTypeSyntax Type { get; init; } = null!;

    internal int Offset { get; init; }
}

/// <summary>An exact decimal in lowest terms: no trailing zero in the significand, and zero is 0e0.</summary>
internal readonly struct GesSchemaDecimal : IEquatable<GesSchemaDecimal>
{
    internal GesSchemaDecimal(long significand, int exponent)
    {
        if (significand == 0) exponent = 0;
        while (significand != 0 && significand % 10 == 0)
        {
            significand /= 10;
            exponent++;
        }

        Significand = significand;
        Exponent = exponent;
    }

    internal long Significand { get; }

    internal int Exponent { get; }

    // The canonical spelling of the schema hash, with ASCII signs whatever the current culture.
    internal string Canonical => Significand.ToString(System.Globalization.CultureInfo.InvariantCulture) + "e" + Exponent.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool Equals(GesSchemaDecimal other) => Significand == other.Significand && Exponent == other.Exponent;

    public override bool Equals(object? obj) => obj is GesSchemaDecimal other && Equals(other);

    public override int GetHashCode() => (Significand.GetHashCode() * 31) ^ Exponent;
}

/// <summary>A literal, a constant, or a name of a let or parameter in a bound, step, delta range or let.</summary>
internal sealed class GesSchemaValueSyntax
{
    internal GesSchemaDecimal Value { get; init; }

    internal GesQuantityUnit Unit { get; init; }

    internal bool IsPercent { get; init; }

    // The spelling of a literal, which formatting keeps.
    internal string Text { get; init; } = "";

    // The decoded text of a quoted bound of a date and time type, `'2026-01-01'`; null for every other value.
    internal string? Quoted { get; init; }

    // The name of a constant, or a lowercase name of a let of the schema or a parameter of the file; empty for a literal.
    internal string Constant { get; init; } = "";

    internal string Name { get; init; } = "";

    internal int Offset { get; init; }
}

internal sealed class GesSchemaConstraintsSyntax
{
    internal bool Integer { get; init; }

    internal bool Wrapping { get; init; }

    internal GesSchemaValueSyntax? Lower { get; init; }

    internal GesSchemaValueSyntax? Upper { get; init; }

    internal GesSchemaValueSyntax? Step { get; init; }

    internal GesSchemaValueSyntax? Delta { get; init; }
}

internal sealed class GesSchemaAxisSyntax
{
    // x, y, z, or the radius of a Disc.
    internal string Axis { get; init; } = "";

    internal GesSchemaConstraintsSyntax Constraints { get; init; } = new();

    internal int Offset { get; init; }
}

internal sealed class GesSchemaTypeSyntax
{
    internal GesSchemaTypeKind Kind { get; init; }

    internal GesQuantityUnit Unit { get; init; }

    // Whether the word `unit` stands in place of a unit, which only extension and external declarations write: one unit or none,
    // the same at every place of the declaration (specs/Schemas.md#the-unit-word).
    internal bool FreeUnit { get; init; }

    // The referenced schema's name, a handle type's name without `@`, or for a Quantity and a spatial type whether a unit was written.
    internal string Name { get; init; } = "";

    // A handle type written `@Name~`, with its version.
    internal bool Versioned { get; init; }

    // The projection of a handle type written `@Name(:P)`, without ':', and where it starts; empty otherwise.
    internal string Projection { get; init; } = "";

    internal int ProjectionOffset { get; init; }

    // The filtered projection of a handle type written `@Name in :P`, without ':', whose rule the entry it names passes, and
    // where it starts; empty otherwise (specs/Schemas.md#restricted-handles).
    internal string Within { get; init; } = "";

    internal int WithinOffset { get; init; }

    // The key handle type of a handle Map `:Map(@Name → T)`, empty for any other type, and where it starts.
    internal string Key { get; init; } = "";

    internal int KeyOffset { get; init; }

    internal string[]? Tags { get; init; }

    // The schema of the details a `:Failure ... with :Details` may have, without ':', and where it starts; empty for any other type.
    internal string Details { get; init; } = "";

    internal int DetailsOffset { get; init; }

    // The written maximum of Text and List, or the let that holds it, and where that name starts.
    internal long? Max { get; init; }

    internal string MaxName { get; init; } = "";

    internal int MaxOffset { get; init; }

    // Whether a Text was written `untrimmed`: a network that trims its client's Texts keeps it as sent.
    internal bool Untrimmed { get; init; }

    // Whether a List's maximum was written `exactly n`: the List always holds that many elements.
    internal bool Exact { get; init; }

    // The alternatives of a List's element.
    internal GesSchemaTypeSyntax[]? Element { get; init; }

    // The written `depth` of a List whose element is the schema that declares it, and where it starts; 0 without one.
    internal int Depth { get; init; }

    internal int DepthOffset { get; init; }

    internal GesSchemaConstraintsSyntax Constraints { get; init; } = new();

    // The parts a `:Duration` holds, `exact` or `calendar` when written.
    internal GesSchemaDurationForm DurationForm { get; init; }

    internal GesSchemaAxisSyntax[]? Axes { get; init; }

    internal int Offset { get; init; }

    // The kind of type a `:Type` holds, and for `:Type of @Name` or `:Type of :Name` that name with its prefix and where it starts.
    internal GesSchemaTypeBound Bound { get; init; }

    internal string BoundName { get; init; } = "";

    internal int BoundOffset { get; init; }

    // The anchor of a dependent field (specs/Schemas.md#dependent-fields): how it relates, the field it names and where.
    internal GesSchemaAnchorKind Anchor { get; init; }

    internal string AnchorName { get; init; } = "";

    internal int AnchorOffset { get; init; }

    // The root lists of `path in f with roots r, s`, and where each starts.
    internal string[] Roots { get; init; } = [];

    internal int[] RootOffsets { get; init; } = [];

    // `relative`, the sibling of `relative to g` and the enclosing field of `relative to enclosing g`, with where each starts.
    internal bool Relative { get; init; }

    internal string RelativeTo { get; init; } = "";

    internal int RelativeToOffset { get; init; }

    internal string Enclosing { get; init; } = "";

    internal int EnclosingOffset { get; init; }

    // The Tag field `t` of `relative to enclosing g or t (#a: :A, ...)` and where it starts, with the type each listed tag
    // starts a path at (specs/Schemas.md#dependent-fields); empty without the clause.
    internal string EnclosingTag { get; init; } = "";

    internal int EnclosingTagOffset { get; init; }

    internal GesSchemaTagStartSyntax[] TagStarts { get; init; } = [];

    // Whether `or first` follows the anchor, so that a value left out stands for the first name, and the Tag field `t` of
    // `when t (#a, ...)`, also after `in :P`, with its listed tags, where each starts (specs/Schemas.md#dependent-fields); empty
    // without the clause.
    internal bool OrFirst { get; init; }

    internal string When { get; init; } = "";

    internal int WhenOffset { get; init; }

    internal GesSchemaWhenTagSyntax[] WhenTags { get; init; } = [];

    // The List in the entry the anchor's handle names, of `name in h.l` and `covering h.l by ...`; null for an anchor of the own
    // entry.
    internal GesSchemaEntryListSyntax? EntryList { get; init; }

    // The label of a union alternative, such as `bind` in `bind: :Loadout_UnitBind`, or empty, and where it starts.
    internal string Label { get; set; } = "";

    internal int LabelOffset { get; set; }
}

// One `#tag: :Type` pair of an enclosing tag clause: the tag without '#', where it starts, and the type it starts a path at.
internal sealed class GesSchemaTagStartSyntax
{
    internal string Tag { get; init; } = "";

    internal int Offset { get; init; }

    internal GesSchemaTypeSyntax Type { get; init; } = null!;
}

// The keyed List `l` of `h.l` in the entry a handle names and, for a covering List, the fields that name its entries: `n` of
// `by n`, or the Tag `t` of `by t (#a: n, ...)` with a field for each listed tag, and the Boolean field `b` of `unless b`; empty
// without the clause (specs/Schemas.md#names-in-another-entry).
internal sealed class GesSchemaEntryListSyntax
{
    internal string List { get; init; } = "";

    internal int ListOffset { get; init; }

    internal string By { get; init; } = "";

    internal int ByOffset { get; init; }

    internal GesSchemaByTagSyntax[] ByTags { get; init; } = [];

    internal string Unless { get; init; } = "";

    internal int UnlessOffset { get; init; }

    // The clause where a named type is used, at whose position its errors stand.
    internal GesSchemaEntryListSyntax At(int offset) => new()
    {
        List = List,
        ListOffset = offset,
        By = By,
        ByOffset = offset,
        ByTags = System.Array.ConvertAll(ByTags, tag => tag with { Offset = offset, FieldOffset = offset }),
        Unless = Unless,
        UnlessOffset = offset
    };

    // ` by n` or ` by t (#a: n, ...)`, and ` or first` and ` unless b`, with the marks between a tag and its field and between two
    // pairs that the reader or the canonical form writes.
    internal void WriteBy(System.Text.StringBuilder builder, bool orFirst, string fieldMark, string pairMark)
    {
        if (By.Length > 0) builder.Append(" by ").Append(By);
        for (var index = 0; index < ByTags.Length; index++)
            builder.Append(index == 0 ? " (#" : pairMark + "#").Append(ByTags[index].Tag).Append(fieldMark).Append(ByTags[index].Field);
        if (ByTags.Length > 0) builder.Append(')');
        if (orFirst) builder.Append(" or first");
        if (Unless.Length > 0) builder.Append(" unless ").Append(Unless);
    }
}

// One pair of `by t (#a: n, ...)`: the tag without '#' and the field that names an entry under it, and where each starts.
internal readonly record struct GesSchemaByTagSyntax(string Tag, int Offset, string Field, int FieldOffset);

// One tag of a `when t (#a, ...)` clause, without '#', and where it starts.
internal readonly record struct GesSchemaWhenTagSyntax(string Tag, int Offset);

internal sealed class GesSchemaFieldSyntax
{
    internal string Name { get; init; } = "";

    internal bool Unlabeled { get; init; }

    internal GesSchemaTypeSyntax[] Alternatives { get; init; } = [];

    internal GesSchemaFieldMarker Marker { get; init; }

    // The part of a block the field fills, `block word`, `block value` or `block body`, and where its `block` starts.
    internal GesSchemaBlockPart Block { get; init; }

    internal int BlockOffset { get; init; }

    internal GesSchemaDefaultSyntax? Default { get; init; }

    // The expression of a field written `computed by`, which is never encoded.
    internal GesSchemaExpressionSyntax? Computed { get; init; }

    // The index of the entry among all fields, lets and withs of its schema, which orders computed and taken fields.
    internal int Sequence { get; set; }

    internal int Offset { get; init; }
}

internal enum GesSchemaExpressionKind : byte
{
    Literal,
    Boolean,
    Constant,
    Name,
    Member,
    Negate,
    Not,
    Abs,
    Binary,
    Choice,
    Min,
    Max,
    Clamp,
    Default,
    HasValue,
    Sum,
    Count,
    Any,
    All,
    Function,
    Construct,
    List,
    Select,

    // A tag literal `#name` (Name), which `=` and `<>` compare with a closed Tag.
    Tag,

    // `self`, the handle of the entry a visibility rule tests.
    Self,

    // `party.name` (Name), a party value of the network a visibility rule reads.
    Party,

    // A meta member `handle.@name` (Name) of a handle a visibility rule reads.
    Meta
}

internal enum GesSchemaBinaryOperator : byte
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Equal,
    NotEqual,
    And,
    Or,
    Power
}

// An expression of a computed field, a subset of GES expressions with their spellings. A Member reads Name from its one
// child; a Choice holds value and condition pairs and then the fallback; Sum holds its list and, with a variable in Name,
// the projection, and Count the condition after `where`, which Any and All always hold; Clamp holds the value and both bounds; a Function holds its arguments and the function's ASCII spelling in
// Name, such as `sqrt`, `round half up` or `atan2`. A Construct builds the spatial type in Name (`Vector`, `Point`, `Box`,
// `Disc` or `Poly`) from its arguments, each with its label in Labels or an empty one for a positional argument; a List holds
// the items of a list literal; Select holds its list and the projection, with its variable in Name.
internal sealed class GesSchemaExpressionSyntax
{
    internal GesSchemaExpressionKind Kind { get; init; }

    internal GesSchemaBinaryOperator Operator { get; init; }

    internal GesSchemaValueSyntax? Literal { get; init; }

    internal bool Boolean { get; init; }

    internal string Name { get; init; } = "";

    internal GesSchemaExpressionSyntax[] Children { get; init; } = [];

    // The label of each argument of a Construct, empty for a positional one.
    internal string[] Labels { get; init; } = [];

    // The depth of the tree below and including this node, which the reader limits.
    internal int Depth { get; init; } = 1;

    internal int Offset { get; init; }
}

// The value a field takes when a value or document leaves it out: `default` with a number, a constant, a let or a sibling field
// (both in Value), `true` or `false`, a tag, a text literal, or a record literal such as `[:]` or `[efficiency: 90%]`.
internal sealed class GesSchemaDefaultSyntax
{
    internal GesSchemaValueSyntax? Value { get; init; }

    internal bool? Boolean { get; init; }

    internal string? Tag { get; init; }

    // The decoded text of a text literal, `"17:00"` or `'it''s'`.
    internal string? Text { get; init; }

    // The named fields of a record literal in written order, empty for `[:]`; null for every other default.
    internal GesSchemaRecordEntrySyntax[]? Record { get; init; }

    // Whether the default is `[]`, the empty List.
    internal bool EmptyList { get; init; }

    internal int Offset { get; init; }
}

// One `name: value` of a record literal; the value is again a number, a constant, `true`, `false`, a tag, a text or a record
// literal.
internal sealed class GesSchemaRecordEntrySyntax
{
    internal string Name { get; init; } = "";

    internal GesSchemaDefaultSyntax Value { get; init; } = null!;

    internal int Offset { get; init; }
}

// A constant of a schema, `let name be value`, which its fields can name.
internal sealed class GesSchemaLetSyntax
{
    internal string Name { get; init; } = "";

    internal GesSchemaValueSyntax Value { get; init; } = null!;

    internal int Offset { get; init; }
}

// `with :Name all optional without (a, b)` inside a schema: the fields of another schema, copied where it stands.
internal sealed class GesSchemaWithSyntax
{
    internal string Name { get; init; } = "";

    internal bool AllOptional { get; init; }

    internal string[] Without { get; init; } = [];

    internal int[] WithoutOffsets { get; init; } = [];

    // The number of the schema's own fields declared before it.
    internal int Position { get; init; }

    // The index of the entry among all fields, lets and withs of its schema.
    internal int Sequence { get; init; }

    internal int Offset { get; init; }
}

// One `function name(...) -> result [optional]` or `predicate name(...)` of an `extension` block.
internal sealed class GesSchemaExtensionMemberSyntax
{
    internal string Name { get; init; } = "";

    internal bool IsPredicate { get; init; }

    internal GesSchemaFieldSyntax[] Arguments { get; init; } = [];

    // The alternatives of the result, whether `optional` follows them and where they start; empty for a predicate.
    internal GesSchemaTypeSyntax[] Result { get; init; } = [];

    internal bool ResultOptional { get; init; }

    internal int ResultOffset { get; init; }

    internal int Offset { get; init; }
}

// One `constructor (a, b: :Type optional)` of an `external` declaration. An argument written without a type has no alternatives
// and takes those of the field it names.
internal sealed class GesSchemaConstructorSyntax
{
    internal GesSchemaFieldSyntax[] Arguments { get; init; } = [];

    internal int Offset { get; init; }
}

// One entry of an `imports` block, a standard import of the host or, after the word `open`, one that scripts may write themselves. The
// places of the import count in the schema source.
internal sealed record GesSchemaImportEntrySyntax(GesImportSyntax Import, bool IsOpen, int Offset);

internal sealed class GesSchemaDeclarationSyntax
{
    internal GesSchemaDeclarationKind Kind { get; init; }

    internal string Name { get; init; } = "";

    internal int Offset { get; init; }

    // Where its name ends, through which an error about the whole declaration reaches.
    internal int NameEnd { get; set; }

    // A declaration that was not read: only its text is known and, where its head was read so far, its kind and name.
    internal bool IsBroken { get; set; }

    // Whether something of a declaration that was read is missing: a broken entry, its closing bracket or what stands behind it and is no
    // declaration.
    internal bool IsIncomplete { get; set; }

    // The text that was not read and belongs to it, or may; null without any.
    internal List<(int Start, int End)>? Skipped { get; set; }

    // Notes texts that were not read as they are meant, in their order, and takes the entries in them out again.
    internal void Skip(List<(int Start, int End)> texts)
    {
        (Skipped ??= []).AddRange(texts);
        Fields = Array.FindAll(Fields, field => IsKept(field.Offset));
        Computed = Array.FindAll(Computed, field => IsKept(field.Offset));
        Lets = Array.FindAll(Lets, let => IsKept(let.Offset));
        Withs = Array.FindAll(Withs, with => IsKept(with.Offset));
        ExtensionMembers = Array.FindAll(ExtensionMembers, member => IsKept(member.Offset));
        Constructors = Array.FindAll(Constructors, constructor => IsKept(constructor.Offset));
        ImportEntries = Array.FindAll(ImportEntries, entry => IsKept(entry.Offset));
        var member = 0;
        Members = Array.FindAll(Members, _ => IsKept(MemberOffsets[member++]));
        MemberOffsets = Array.FindAll(MemberOffsets, IsKept);
        Routes = Array.FindAll(Routes, route => IsKept(route.Offset));
        Parties = Array.FindAll(Parties, party => IsKept(party.Offset));
        Taken = Array.FindAll(Taken, taken => IsKept(taken.Offset));
        if (!IsKept(FilterOffset)) Filter = null;

        bool IsKept(int offset)
        {
            var (low, high) = (0, texts.Count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (texts[middle].Start <= offset) low = middle + 1;
                else high = middle;
            }

            // Two texts overlap only where the first is an entry that the second goes on with.
            return (low == 0 || offset >= texts[low - 1].End) && (low < 2 || offset >= texts[low - 2].End);
        }
    }

    internal GesSchemaValueSyntax? Value { get; init; }

    // The kind and unit of a parameter.
    internal GesSchemaTypeSyntax? Type { get; init; }

    internal GesSchemaFieldSyntax[] Fields { get; set; } = [];

    internal GesSchemaLetSyntax[] Lets { get; set; } = [];

    internal GesSchemaWithSyntax[] Withs { get; set; } = [];

    // The fields written `computed by`, in declared order; Fields holds the others.
    internal GesSchemaFieldSyntax[] Computed { get; set; } = [];

    // An abstract schema only lends its fields with `with`.
    internal bool Abstract { get; set; }

    // An open schema can be extended by `extend schema` blocks.
    internal bool Open { get; set; }

    // Where the schema an `extend schema :Name` block extends, its name, is written.
    internal int TargetOffset { get; init; }

    // A shared constant is visible in every source of its schema set.
    internal bool Shared { get; set; }

    // A packed schema is one machine word; its width is 8, 16, 32 or 64 when written as `packed(width)`, else 0.
    internal bool Packed { get; set; }

    internal int PackedWidth { get; set; }

    internal int PackedOffset { get; set; }

    internal string[] Tags { get; init; } = [];

    // The members of an `extension` block, whose namespace without `:` is its name.
    internal GesSchemaExtensionMemberSyntax[] ExtensionMembers { get; set; } = [];

    // The constructors of an `external` declaration, whose fields are Fields.
    internal GesSchemaConstructorSyntax[] Constructors { get; set; } = [];

    // The entries of an `imports` block.
    internal GesSchemaImportEntrySyntax[] ImportEntries { get; set; } = [];

    // The alternatives of a named type, `type :Name as :A | :B`, one or more.
    internal GesSchemaTypeSyntax[] Union { get; init; } = [];

    internal string[] Members { get; set; } = [];

    internal int[] MemberOffsets { get; set; } = [];

    // The routes of a network in declared order.
    internal GesSchemaRouteSyntax[] Routes { get; set; } = [];

    // The party values of a network in declared order.
    internal GesSchemaPartySyntax[] Parties { get; set; } = [];

    // How many routes stand before a network's line `trim text from client`; null without the line.
    internal int? TrimIndex { get; init; }

    // The fields a projection takes from its source, which State names, in written order; TakesAll without `as { … }`,
    // where the projection takes every stored field of its source under its own name.
    internal GesSchemaTakenSyntax[] Taken { get; set; } = [];

    internal bool TakesAll { get; init; }

    // The rule of a filtered projection written `where`, and where the word starts; null without one.
    internal GesSchemaExpressionSyntax? Filter { get; set; }

    internal int FilterOffset { get; init; }

    // A handle declaration: its state schema (empty for a type without state), its form, the root without `@` of a type attached to
    // or keyed by one or leasing one, the id of a plain type or the optional part of the others, the version kind and the revision's type, each
    // with where it starts.
    internal string State { get; init; } = "";

    internal int StateOffset { get; init; }

    internal GesSchemaHandleForm Form { get; init; }

    internal string Root { get; init; } = "";

    internal int RootOffset { get; init; }

    internal GesSchemaTypeSyntax? Id { get; init; }

    internal GesHandleVersionKind Version { get; init; }

    internal GesSchemaTypeSyntax? Revision { get; init; }

    internal int VersionOffset { get; init; }

    // The owner's policy of a handle type (specs/Schemas.md#handles): its conflict policy, the most `@Conflict` entries a
    // `conflicts keep` type holds (0 when not written), whether `without overwrite` forbids blind writes, and where the
    // `conflicts` clause starts (0 without one).
    internal GesConflictPolicy Conflicts { get; init; }

    internal int MaxConflicts { get; init; }

    internal bool WithoutOverwrite { get; init; }

    internal int ConflictsOffset { get; init; }

    // What happens to the entries when their root is removed, and where the `on remove` clause starts (0 without one).
    internal GesRemovePolicy OnRemove { get; init; }

    internal int OnRemoveOffset { get; init; }

    // The times of a lease type, `idle <time> [grace <time>]`: how long a lease outlives its holder's last action, null for any
    // other type, and how long it outlives the holder's suspended session, null when not written.
    internal GesSchemaValueSyntax? Idle { get; init; }

    internal GesSchemaValueSyntax? Grace { get; init; }

    // The group of a wire or model root, or null when the declaration has no such role.
    internal string? WireGroup { get; set; }

    internal string? ModelGroup { get; set; }
}

// A field a projection takes: its name and the path of field names from the source's root, one segment for a bare name.
internal sealed class GesSchemaTakenSyntax
{
    internal string Name { get; init; } = "";

    internal string[] Path { get; init; } = [];

    internal int Offset { get; init; }

    // Where each path segment starts.
    internal int[] PathOffsets { get; init; } = [];
}

internal sealed class GesSchemaDiagnostic
{
    internal const string Syntax = "schema.syntax";
    internal const string DuplicateName = "schema.duplicateName";
    internal const string UnknownName = "schema.unknownName";
    internal const string AmbiguousName = "schema.ambiguousName";
    internal const string Cycle = "schema.cycle";
    internal const string UnitMismatch = "schema.unitMismatch";
    internal const string InvalidRange = "schema.invalidRange";
    internal const string InvalidStep = "schema.invalidStep";
    internal const string InvalidConstraint = "schema.invalidConstraint";
    internal const string NotEncodable = "schema.notEncodable";
    internal const string InvalidKey = "schema.invalidKey";
    internal const string InvalidUnion = "schema.invalidUnion";
    internal const string InvalidBound = "schema.invalidBound";
    internal const string TooWide = "schema.tooWide";
    internal const string TooLarge = "schema.tooLarge";
    internal const string InvalidRole = "schema.invalidRole";
    internal const string DuplicateRole = "schema.duplicateRole";
    internal const string InvalidDefault = "schema.invalidDefault";
    internal const string InvalidAbstract = "schema.invalidAbstract";
    internal const string PackedField = "schema.packedField";
    internal const string PackedTooWide = "schema.packedTooWide";
    internal const string InvalidExpression = "schema.invalidExpression";
    internal const string ComputedMayBeAbsent = "schema.computedMayBeAbsent";
    internal const string InvalidRoute = "schema.invalidRoute";
    internal const string DuplicateRoute = "schema.duplicateRoute";
    internal const string InvalidHandle = "schema.invalidHandle";
    internal const string InvalidProjection = "schema.invalidProjection";
    internal const string InvalidAnchor = "schema.invalidAnchor";
    internal const string InvalidRoot = "schema.invalidRoot";
    internal const string InvalidBlock = "schema.invalidBlock";
    internal const string ReservedName = "schema.reservedName";
    internal const string InvalidExtension = "schema.invalidExtension";
    internal const string InvalidExternal = "schema.invalidExternal";
    internal const string InvalidExtend = "schema.invalidExtend";

    internal GesSchemaDiagnostic(string code, int offset, int end, (int Line, int Column) place, (int Line, int Column) endPlace, string message)
    {
        Code = code;
        Offset = offset;
        End = end;
        (Line, Column) = place;
        (EndLine, EndColumn) = endPlace;
        Message = message;
    }

    internal string Code { get; }

    internal int Offset { get; }

    // Where the token at the error ends (specs/Schemas.md#source-errors).
    internal int End { get; }

    internal int Line { get; }

    internal int Column { get; }

    internal int EndLine { get; }

    internal int EndColumn { get; }

    internal string Message { get; }
}

internal sealed class GesSchemaSourceSyntax
{
    internal GesSchemaSourceSyntax(string text, GesSchemaDeclarationSyntax[] declarations, GesSchemaDiagnostic[] errors)
    {
        Text = text;
        Declarations = declarations;
        Errors = errors;
    }

    internal string Text { get; }

    internal GesSchemaDeclarationSyntax[] Declarations { get; }

    // Every syntax error, in the order of the text. With one, Declarations holds what could be read, and of a broken declaration what is known.
    internal GesSchemaDiagnostic[] Errors { get; }

    // The module the source names (specs/Schemas.md#schema-modules), or empty, and where its declaration starts.
    internal string Module { get; init; } = "";

    internal int ModuleOffset { get; init; }

    internal int ModuleEnd { get; init; }
}
