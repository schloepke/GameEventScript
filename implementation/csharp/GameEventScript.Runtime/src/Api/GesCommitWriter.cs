// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Native code that writes each commit of a host's own storage, for example to files, before the commit counts
/// (specs/HostRuntime.md#commit-writer). Register it with <see cref="GesHostBuilder.WithCommitWriter"/>.
/// </summary>
public interface IGesCommitWriter
{
    /// <summary>
    /// Writes one transaction that changes entries of types the host keeps with <see cref="GesHostBuilder.WithHandleStorage"/>.
    /// The host calls it once per transaction on its serial path, after every check and before anything changes; when it
    /// returns, the host commits.
    /// </summary>
    /// <remarks>
    /// Throwing rejects the whole transaction with <c>#sourceFailed</c>, or with <c>#documentLimit</c> when it is the
    /// <c>document.limitExceeded</c> of a print the host could not load, and promises that nothing of the transaction was kept; the
    /// host does not report the exception. A writer that cannot tell whether it kept something throws a
    /// <see cref="GesFatalRuntimeException"/>, after which the host must not be used any further.
    /// </remarks>
    /// <param name="commit">The transaction; valid only during this invocation.</param>
    void Write(GesStorageCommit commit);
}

/// <summary>What kind of transaction a <see cref="GesStorageCommit"/> is.</summary>
public enum GesStorageCommitKind
{
    /// <summary>A transaction block of a script of the host.</summary>
    Block,

    /// <summary>A change request the host decided as the owner.</summary>
    ChangeRequest,

    /// <summary>The compensation of a change request.</summary>
    Compensation,

    /// <summary>A store load (<see cref="GameEventScriptHost.LoadStores"/>).</summary>
    Load,
}

/// <summary>One entry a <see cref="GesStorageCommit"/> creates, changes or removes.</summary>
public readonly struct GesCommitChange
{
    internal GesCommitChange(GesHandleChangeKind kind, GesHandle handle, GesValue state, long revision)
    {
        Kind = kind;
        Handle = handle;
        State = state;
        Revision = revision;
    }

    /// <summary>Gets how the entry changes.</summary>
    public GesHandleChangeKind Kind { get; }

    /// <summary>Gets the entry's handle, without a version.</summary>
    public GesHandle Handle { get; }

    /// <summary>
    /// Gets the entry's new state: its normalized Record without computed fields and without absent optional fields; Nothing
    /// for a removal.
    /// </summary>
    public GesValue State { get; }

    /// <summary>
    /// Gets the revision the change takes, also for a removal, where the type is <c>versioned by revision</c>; 0 for every
    /// other type.
    /// </summary>
    public long Revision { get; }
}

/// <summary>
/// One transaction of a host's own storage that an <see cref="IGesCommitWriter"/> writes before it counts
/// (specs/HostRuntime.md#commit-writer). It is valid only during <see cref="IGesCommitWriter.Write"/>: every member and every
/// list it gave throws <see cref="InvalidOperationException"/> afterwards. The handles and states in it may be kept.
/// </summary>
public sealed class GesStorageCommit
{
    private readonly GameEventScriptHost _host;
    private readonly CommitList<string> _types;
    private readonly CommitList<GesCommitChange> _changes;
    private GesStorageCommitKind _kind;
    private long _transactionId;
    private int _author;
    private bool _active;
    private bool _typesRead;
    private bool _changesRead;

    internal GesStorageCommit(GameEventScriptHost host)
    {
        _host = host;
        _types = new(this);
        _changes = new(this);
    }

    /// <summary>
    /// Gets the host. Its <see cref="GameEventScriptHost.StoredState"/> and <see cref="GameEventScriptHost.StoredEntries"/> read
    /// the state before the transaction; it refuses to pump, reset, load or print stores during the call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public GameEventScriptHost Host
    {
        get
        {
            RequireActive();
            return _host;
        }
    }

    /// <summary>Gets what kind of transaction it is.</summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public GesStorageCommitKind Kind
    {
        get
        {
            RequireActive();
            return _kind;
        }
    }

    /// <summary>Gets the id the transaction takes, which <c>@Transaction</c> will show.</summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public long TransactionId
    {
        get
        {
            RequireActive();
            return _transactionId;
        }
    }

    /// <summary>
    /// Gets the party whose change request the transaction applies or compensates; 0 for the host's own blocks and loads.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public int Author
    {
        get
        {
            RequireActive();
            return _author;
        }
    }

    /// <summary>Gets the names of the types with changes, without <c>@</c>, in the order the transaction first changes them.</summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public IReadOnlyList<string> Types
    {
        get
        {
            RequireActive();
            if (_typesRead) return _types;
            _host.Storage.CollectCommitTypes(_types.Items);
            _typesRead = true;
            return _types;
        }
    }

    /// <summary>
    /// Gets the changes of all types in application order, in which they take their revisions and store listeners hear them;
    /// the entries removed with their root come last. They are built at the first access.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    public IReadOnlyList<GesCommitChange> Changes
    {
        get
        {
            RequireActive();
            if (_changesRead) return _changes;
            _host.Storage.CollectCommitChanges(_changes.Items);
            _changesRead = true;
            return _changes;
        }
    }

    /// <summary>
    /// Prints types of the host's own storage as they will be after the transaction: the text that
    /// <see cref="GameEventScriptHost.PrintStores"/> gives once it is committed. Each call prints the whole types,
    /// but formats only the entries changed since the last call with the same layout, whose text the host keeps unless
    /// <see cref="GesHostBuilder.WithCommitWriter"/> says otherwise; types printed alone and together have different layouts.
    /// </summary>
    /// <param name="types">
    /// The handle type names without <c>@</c>, in section order, unchanged types included; <see langword="null"/> prints every type
    /// the host's own storage keeps, as <see cref="GameEventScriptHost.PrintStores"/> does.
    /// </param>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>.</param>
    /// <returns>The store document, or an empty text when no type is printed.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="types"/> holds <see langword="null"/>, a name twice or a type the host's own storage does not keep: an
    /// unknown type, a cache or one with a native source.
    /// </exception>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    /// <exception cref="GesDocumentException">
    /// The host could not load the document back: it exceeds the host's <see cref="GameEventScriptHost.StoreDocumentLimits"/> or
    /// nests too deep (<c>document.limitExceeded</c>). Leaving the writer, the exception rejects the
    /// transaction with <c>#documentLimit</c>.
    /// </exception>
    public string PrintStores(IReadOnlyList<string>? types = null, GesDocumentFormat? format = null)
    {
        RequireActive();
        return _host.PrintCommitStores(types, format);
    }

    /// <summary>
    /// Prints types of the host's own storage as they will be after the transaction as UTF-8 bytes, ready for a file: exactly the
    /// UTF-8 form of what <see cref="PrintStores"/> gives for the same arguments, without a byte order mark and without building
    /// that text. A repeated print formats only the changed entries, like <see cref="PrintStores"/>; the host keeps the text of
    /// each entry in the form of the last call, so a writer that uses both calls formats every entry again.
    /// </summary>
    /// <param name="types">
    /// The handle type names without <c>@</c>, in section order, unchanged types included; <see langword="null"/> prints every type
    /// the host's own storage keeps, as <see cref="GameEventScriptHost.PrintStores"/> does.
    /// </param>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>.</param>
    /// <returns>The bytes of the store document, which belong to the caller; none when no type is printed.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="types"/> holds <see langword="null"/>, a name twice or a type the host's own storage does not keep: an
    /// unknown type, a cache or one with a native source.
    /// </exception>
    /// <exception cref="InvalidOperationException">The call of the writer has ended.</exception>
    /// <exception cref="GesDocumentException">
    /// The host could not load the document back: it exceeds the host's <see cref="GameEventScriptHost.StoreDocumentLimits"/>,
    /// which count characters and not bytes, or nests too deep (<c>document.limitExceeded</c>). Leaving the writer, the exception
    /// rejects the transaction with <c>#documentLimit</c>.
    /// </exception>
    public byte[] PrintStoresUtf8(IReadOnlyList<string>? types = null, GesDocumentFormat? format = null)
    {
        RequireActive();
        return _host.PrintCommitStoresUtf8(types, format);
    }

    internal void Begin(GesStorageCommitKind kind, long transactionId, int author)
    {
        _kind = kind;
        _transactionId = transactionId;
        _author = author;
        _active = true;
    }

    internal void End()
    {
        _active = false;
        _typesRead = false;
        _changesRead = false;
        _types.Items.Clear();
        _changes.Items.Clear();
    }

    private void RequireActive()
    {
        if (!_active) throw new InvalidOperationException("A storage commit is valid only while its commit writer is called.");
    }

    // A reused list of the commit that ends with the call.
    private sealed class CommitList<T>(GesStorageCommit commit) : IReadOnlyList<T>
    {
        internal List<T> Items { get; } = [];

        public int Count
        {
            get
            {
                commit.RequireActive();
                return Items.Count;
            }
        }

        public T this[int index]
        {
            get
            {
                commit.RequireActive();
                return Items[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (var index = 0; index < Count; index++) yield return Items[index];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
