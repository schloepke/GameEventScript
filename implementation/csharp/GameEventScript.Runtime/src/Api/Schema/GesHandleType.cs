// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// The form of a handle type's id or part: an integer with a closed range or a Text with a maximum. An id of several values
/// is a Text too, of at most its longest canonical text (specs/Schemas.md#ids-of-several-values).
/// </summary>
public readonly partial struct GesHandleKey
{
    internal GesHandleKey(bool isText, long minimum, long maximum, long maxLength, GesIdForm? form = null)
    {
        Form = form;
        IsText = isText;
        Minimum = minimum;
        Maximum = maximum;
        MaxLength = maxLength;
    }

    /// <summary>Gets whether the key is a Text; otherwise it is an integer Number.</summary>
    public bool IsText { get; }

    /// <summary>Gets the smallest integer key; 0 for a Text.</summary>
    public long Minimum { get; }

    /// <summary>Gets the largest integer key; 0 for a Text.</summary>
    public long Maximum { get; }

    /// <summary>Gets the maximum of a Text key in UTF-8 bytes; 0 for an integer.</summary>
    public long MaxLength { get; }

    // The form of an id of several values, whose Text is their canonical text; null for any other key.
    internal GesIdForm? Form { get; }
}

/// <summary>
/// The declarative description of one <c>handle</c> declaration of a schema set: a reference type to objects that live outside
/// the host, the schema of their state and the form of their identity and version.
/// </summary>
public sealed partial class GesHandleType
{
    private readonly GesResolvedHandle _handle;
    private readonly IReadOnlyDictionary<string, GesResolvedDeclaration> _declarations;
    private readonly GesHandleType? _internalRoot;

    // The form of the id of several values the type or its root has; null for a Number or Text id.
    private readonly GesIdForm? _idForm;

    internal GesHandleType(GesResolvedHandle handle, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        _handle = handle;
        _declarations = declarations;
        Name = handle.Name;
        Module = handle.Scope.Module;
        StateName = handle.State?.Name ?? "";
        IsKeyed = handle.IsKeyed;
        var key = Key(handle.Id);
        _idForm = (handle.Root ?? handle).Id.IdForm;
        if (handle.HasPart) Part = key;
        else Id = key;
        Version = handle.VersionKind;
        Conflicts = handle.Syntax.Conflicts;
        if (Conflicts == GesConflictPolicy.Keep) MaxConflicts = handle.Syntax.MaxConflicts > 0 ? handle.Syntax.MaxConflicts : DefaultMaxConflicts;
        ForbidsOverwrite = handle.Syntax.WithoutOverwrite;
        OnRemove = handle.Attached ? GesRemovePolicy.Cascade : handle.Syntax.OnRemove;
        IdleMicroseconds = handle.IdleMicroseconds;
        GraceMicroseconds = handle.GraceMicroseconds;
        CanonicalForm = GesSchemaCanonical.HandleForm(handle);
        Hash = GesSchemaCanonical.Hash(CanonicalForm);
    }

    // An internal type, declared by a script's `handle` and stored by the host (specs/Language.md#internal-stores): it has no
    // schema declaration, its state is a record of the Program, and its canonical form names its identity only.
    private GesHandleType(string name, string stateName, GesHandleKey key, GesHandleType? root, bool hasPart)
    {
        _handle = null!;
        _declarations = NoDeclarations;
        _internalRoot = root;
        IsInternal = true;
        Name = name;
        StateName = stateName;
        IsKeyed = root is not null;
        if (hasPart) Part = key;
        else Id = root is null ? key : root.Id;
        Version = GesHandleVersionKind.Revision;
        var form = new StringBuilder("internal @").Append(name).Append(" of :").Append(stateName);
        if (root is not null) form.Append(" keyed by @").Append(root.Name);
        if (root is null || hasPart)
            form.Append(root is null ? " with id " : " with part ").Append(key.IsText ? $":Text max {key.MaxLength}" : $":Number integer between {key.Minimum} and {key.Maximum}");
        form.Append('\n');
        if (root is not null) form.Append(root.CanonicalForm);
        CanonicalForm = form.ToString();
        Hash = GesSchemaCanonical.Hash(CanonicalForm);
        LinkHash = Hash;
    }

    // Creates an internal type; `key` is the id of a type without a root, else the part (ignored when `hasPart` is false).
    internal static GesHandleType CreateInternal(string name, string stateName, GesHandleKey key, GesHandleType? root, bool hasPart)
        => new(name, stateName, key, root, hasPart);

    // The name of the built-in internal type of the transaction log (specs/Language.md#transactions).
    internal const string TransactionTypeName = "Transaction";

    // The built-in `@Transaction`: its id is the host's transaction id, its state the log entry.
    internal static GesHandleType Transaction { get; } = new(TransactionTypeName, TransactionTypeName, new GesHandleKey(false, 1, long.MaxValue, 0), null, false);

    // The name of the built-in internal type of parked conflicts (specs/Language.md#parked-conflicts).
    internal const string ConflictTypeName = "Conflict";

    // The most UTF-8 bytes of a `@Conflict` part: the handle text without `@`, `/` and the path.
    internal const int ConflictPartLength = 65535;

    // The built-in `@Conflict`: keyed by the owner's transaction id, with the conflicting entry and path as its Text part.
    internal static GesHandleType Conflict { get; } = new(ConflictTypeName, ConflictTypeName, new GesHandleKey(true, 0, 0, ConflictPartLength), Transaction, true);

    // Creates a key of an internal type.
    internal static GesHandleKey InternalKey(bool isText, long minimum, long maximum, long maxLength) => new(isText, minimum, maximum, maxLength);

    /// <summary>
    /// Gets whether the type is internal: declared by a script's <c>handle</c>, owned and stored by the host and never sent
    /// to another party (specs/Language.md#internal-stores).
    /// </summary>
    internal bool IsInternal { get; }

    /// <summary>Gets the name, without the leading <c>@</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the module of the source that declares the type; empty when that source names none and for a type a script declares.
    /// It is not part of the canonical form or any hash (specs/Schemas.md#schema-modules).</summary>
    public string Module { get; } = "";

    /// <summary>Gets the name of the state schema, without the leading <c>:</c>; empty for a type without state.</summary>
    public string StateName { get; }

    /// <summary>Gets whether the type has a state schema; a type without one only names objects and their versions.</summary>
    public bool HasState => StateName.Length > 0;

    // Whether an entry needs its root in the host's own storage: an attached type, or a keyed one declared `on remove cascade`
    // or `on remove restrict` (specs/HostRuntime.md#entries-and-their-root).
    internal bool LivesWithRoot => OnRemove != GesRemovePolicy.Keep;

    // Whether the type is attached to a root, whose owner's removal ends its entries on every client (specs/Network.md#attached-types).
    internal bool IsAttached => !IsInternal && !IsKeyed && Root is not null;

    // Whether the type holds the leases on its root's entries (`leases @Root`), a keyed type without part, version and policies
    // (specs/Schemas.md#handles).
    internal bool IsLease => IdleMicroseconds > 0;

    // The declared times of a lease type in microseconds, rounded up: how long a lease outlives its holder's last action, and
    // how long the holder's suspended session; 0 for any other type. Owner policy only, outside the canonical form and the hashes.
    internal long IdleMicroseconds { get; }

    internal long GraceMicroseconds { get; }

    // The names of the keyed types of the schema set with `on remove cascade` or `on remove restrict` whose root this type is.
    internal List<string> RuledTypes { get; } = [];

    // The names of the types of the schema set that are attached to this one.
    internal List<string> AttachedTypes { get; } = [];

    // The name of the type of the schema set that holds the leases on this one's entries; null without one.
    internal string? LeaseTypeName { get; set; }

    /// <summary>
    /// Gets the form of the id; for a type with a root and without a part its root's, since its identity is the root's id; null
    /// for a type with a part, whose identity is its root's id and its part.
    /// </summary>
    public GesHandleKey? Id { get; }

    /// <summary>Gets the form of the part of a type attached to or keyed by a root; null when it has none.</summary>
    public GesHandleKey? Part { get; }

    /// <summary>Gets the kind of version: a type attached to a root has its root's, a keyed type its own.</summary>
    public GesHandleVersionKind Version { get; }

    /// <summary>
    /// Gets what the owner does with a change request whose base no longer matches: <see cref="GesConflictPolicy.Reject"/>
    /// unless the declaration says <c>conflicts keep</c>. Owner policy only, outside the canonical form and the hashes.
    /// </summary>
    public GesConflictPolicy Conflicts { get; }

    /// <summary>
    /// Gets the most <c>@Conflict</c> entries the owner keeps for the type: <c>n</c> of <c>conflicts keep max n</c>, 64 for
    /// <c>conflicts keep</c> without a maximum, 0 for a type that rejects conflicts.
    /// </summary>
    public int MaxConflicts { get; }

    /// <summary>
    /// Gets whether the declaration says <c>without overwrite</c>: the owner rejects a request that overwrites without a base,
    /// written <c>transaction overwrite</c> or <c>remove all</c>, with <c>#overwriteForbidden</c>.
    /// </summary>
    public bool ForbidsOverwrite { get; }

    /// <summary>
    /// Gets what happens to the entries when a transaction removes their root from the host's own storage, which keeps both:
    /// the policy of a keyed type's <c>on remove</c> clause, <see cref="GesRemovePolicy.Keep"/> without one and for a type
    /// without a root, and <see cref="GesRemovePolicy.Cascade"/> for a type attached to a root. Owner policy only, outside the
    /// canonical form and the hashes.
    /// </summary>
    public GesRemovePolicy OnRemove { get; }

    // The most @Conflict entries of a `conflicts keep` type without `max n`.
    internal const int DefaultMaxConflicts = 64;

    /// <summary>Gets the root a type is attached to or keyed by; null for a type without a root.</summary>
    public GesHandleType? Root => IsInternal ? _internalRoot : _handle.Root?.Public;

    /// <summary>
    /// Gets whether the type is keyed by its root (<c>keyed by @Root</c>, or <c>leases @Root</c>): its objects have their own version, lifetime and source;
    /// otherwise a type with a root is attached to it (specs/Schemas.md#handles).
    /// </summary>
    public bool IsKeyed { get; }

    /// <summary>Gets the projections of the state schema in the schema set, the projections a handle of this type can read
    /// through, in ascending name order; empty for a type without state (specs/Schemas.md#projections).</summary>
    public IReadOnlyList<GesSchema> Projections { get; private set; } = [];

    /// <summary>Gets the handle hash: FNV-1a 64 over the canonical form.</summary>
    public ulong Hash { get; }

    /// <summary>Gets the canonical form, which the hash runs over: the declaration and, for a type with a root, its root's.</summary>
    public string CanonicalForm { get; }

    /// <summary>
    /// Gets the link hash a Program records for the type: FNV-1a 64 over the canonical form followed by the line
    /// <c>state</c> and the state schema's hash, so a changed state schema fails to link as well (specs/Schemas.md#canonical-form).
    /// </summary>
    public ulong LinkHash { get; private set; }

    /// <summary>
    /// Gets the <see cref="GesSchema.ExtensionHash"/> of the state schema, or 0 for a type without state: the hash of the fields that
    /// <c>extend schema</c> blocks add to the state and everything it reaches. <see cref="Hash"/> and <see cref="LinkHash"/> leave them
    /// out, so a Program and a host link whether or not both know them (specs/Schemas.md#extension-hash).
    /// </summary>
    public ulong ExtensionHash => IsInternal ? 0 : _handle.State?.Public.ExtensionHash ?? 0;

    internal GesResolvedHandle Resolved => _handle;

    // Whether a handle of the type names an entry there can be: the id of several values is spelled canonically. Nothing else
    // is checked, so a type with a Number or Text id takes every handle (specs/Schemas.md#ids-of-several-values).
    internal bool TakesId(GesHandle handle) => _idForm is null || (handle.Id.ValueKind == GesBytecodeTypeKind.Text && _idForm.Accepts(handle.Id.AsText()));

    internal GesIdForm? IdForm => _idForm;

    // The named type the id or part is written as, without `:`, as a field's `Named`; a part-less type's is its root's id.
    // Empty for one written in place and for an internal type.
    internal string KeyNamed => IsInternal ? "" : _handle.Id.Named;

    // The state schema bound without parameters, which encodes change bases (specs/HostRuntime.md#change-bases); null when
    // it needs parameters or has no bound, and the bases hash the state's JSON instead. Hosts on other threads may share
    // the type, so the result is published once as one reference.
    internal GesBoundSchema? BaseSchema
    {
        get
        {
            var slot = System.Threading.Volatile.Read(ref _baseSchema);
            if (slot is null)
            {
                try { slot = _handle.State is { } state ? GesSchemaBinder.Bind(state, new GesSchemaParameters()) : NoBaseSchema; }
                catch (GesSchemaException) { slot = NoBaseSchema; }
                System.Threading.Volatile.Write(ref _baseSchema, slot);
            }

            return slot as GesBoundSchema;
        }
    }

    // The state schema compiled for checking and normalizing; null without a state. Published once as the base schema is.
    internal GesStatePlan? StatePlan
    {
        get
        {
            var plan = System.Threading.Volatile.Read(ref _statePlan);
            if (plan is null)
            {
                plan = _handle.State is { } state && GesStatePlan.Create(state, _declarations) is { } made ? made : NoBaseSchema;
                System.Threading.Volatile.Write(ref _statePlan, plan);
            }

            return plan as GesStatePlan;
        }
    }

    private object? _statePlan;

    private static readonly object NoBaseSchema = new();
    private object? _baseSchema;

    // Called once the state schema has its hash, after every schema of the set is complete.
    // A type without state has its handle hash as its link hash.
    // Each projection of the state adds its name and schema hash, so a Program and a host agree on what it reads.
    internal void CompleteLinkHash()
    {
        if (IsInternal) return;
        if (_handle.State is null)
        {
            LinkHash = Hash;
            return;
        }

        var projections = new List<GesSchema>();
        foreach (var declaration in _declarations.Values)
            if (declaration.Narrows(_handle.State)) projections.Add(declaration.Public);
        projections.Sort((left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
        Projections = new GesReadOnlyArray<GesSchema>(projections);
        var text = new StringBuilder(CanonicalForm).Append("state ").Append(GesSchemaCanonical.Hex(_handle.State.Public.Hash)).Append('\n');
        foreach (var projection in projections) text.Append("projection ").Append(projection.Name).Append(' ').Append(GesSchemaCanonical.Hex(projection.Hash)).Append('\n');
        LinkHash = GesSchemaCanonical.Hash(text.ToString());
    }

    // The projection of this type's state with a name, or null when none of that name narrows it.
    internal GesSchema? FindProjection(string name)
    {
        foreach (var projection in Projections)
            if (projection.Name == name) return projection;
        return null;
    }

    // The declarations of the schema set, by name, so that a nested record of the state finds its schema.
    internal IReadOnlyDictionary<string, GesResolvedDeclaration> Declarations => _declarations;

    private static readonly Dictionary<string, GesResolvedDeclaration> NoDeclarations = new(StringComparer.Ordinal);


    private static GesHandleKey Key(GesResolvedType type)
        => type.Kind == GesSchemaTypeKind.Text ? new GesHandleKey(true, 0, 0, type.Max ?? 0, type.IdForm)
            : new GesHandleKey(false, Integer(type.Constraints.Lower!), Integer(type.Constraints.Upper!), 0);

    private static long Integer(GesResolvedValue value)
    {
        var number = value.Value;
        var result = number.Significand;
        for (var exponent = 0; exponent < number.Exponent; exponent++) result *= 10;
        return result;
    }
}

/// <summary>A resolved <c>handle</c> declaration.</summary>
internal sealed class GesResolvedHandle
{
    internal string Name { get; init; } = "";

    internal int Offset { get; init; }

    internal GesFileScope Scope { get; init; } = null!;

    internal GesSchemaDeclarationSyntax Syntax { get; init; } = null!;

    // The state schema; null for a type without state.
    internal GesResolvedDeclaration? State { get; set; }

    // The root a type is attached to or keyed by, which has no root itself.
    internal GesResolvedHandle? Root { get; set; }

    // The id, or the part of a type with a root; a type with a root and without a part has its root's id.
    internal GesResolvedType Id
    {
        get => _id ?? Root!.Id;
        set => _id = value;
    }

    private GesResolvedType? _id;

    // Whether a type with a root names a part of it; one without a part is one per root and keyed by the root's id.
    internal bool HasPart => Root is not null && Syntax.Id is not null;

    // A type keyed by its root; a lease type is one.
    internal bool IsKeyed => Syntax.Form is GesSchemaHandleForm.Keyed or GesSchemaHandleForm.Lease;

    internal bool IsLease => Syntax.Form == GesSchemaHandleForm.Lease;

    // Whether a lease type names this type as its root; a root has at most one.
    internal bool Leased { get; set; }

    internal long IdleMicroseconds { get; set; }

    internal long GraceMicroseconds { get; set; }

    internal bool Attached => Syntax.Form == GesSchemaHandleForm.Attached;

    // The declared version, or for a type attached to a root its root's.
    internal GesHandleVersionKind VersionKind => Syntax.Form == GesSchemaHandleForm.Attached ? Root!.VersionKind : Syntax.Version;

    // The type whose version a handle carries: an attached type's root, otherwise the type itself.
    internal GesResolvedHandle VersionOwner => Syntax.Form == GesSchemaHandleForm.Attached ? Root! : this;

    internal bool Versioned => VersionKind != GesHandleVersionKind.None;

    // The type of a revision, an integer Number with an optional range.
    internal GesResolvedType? Revision { get; set; }

    internal GesHandleType Public { get; set; } = null!;

    // `handle X` with its form and root, the id or part, the version of a type that is not attached and `stateless` for a type
    // without state; the state's own hash joins only the link hash. A lease type writes the keyed type it is, without its times.
    internal void WriteCanonical(StringBuilder builder)
    {
        builder.Append("handle ").Append(Name);
        switch (Syntax.Form)
        {
            case GesSchemaHandleForm.Attached:
                builder.Append(" attached ").Append(Root!.Name);
                break;
            case GesSchemaHandleForm.Keyed:
            case GesSchemaHandleForm.Lease:
                builder.Append(" keyed ").Append(Root!.Name);
                break;
        }

        builder.Append('\n');
        if (State is null) builder.Append("stateless\n");
        if (Root is null || HasPart)
        {
            builder.Append(Root is null ? "id " : "part ");
            GesSchemaCanonical.WriteHandleType(Id, builder);
            builder.Append('\n');
        }

        if (Syntax.Form == GesSchemaHandleForm.Attached) return;
        builder.Append("version ");
        switch (Syntax.Version)
        {
            case GesHandleVersionKind.None:
                builder.Append("none");
                break;
            case GesHandleVersionKind.GesHash:
                builder.Append("hash(#ges)");
                break;
            case GesHandleVersionKind.Sha1:
                builder.Append("hash(#sha1)");
                break;
            case GesHandleVersionKind.Sha256:
                builder.Append("hash(#sha256)");
                break;
            default:
                builder.Append("revision ");
                GesSchemaCanonical.WriteHandleType(Revision!, builder);
                break;
        }

        builder.Append('\n');
    }
}
