// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

// ReSharper disable UnusedMember.Global

namespace GameEventScript.Api;

/// <summary>
/// Formats a caught exception into non-normative diagnostic text for
/// <see cref="GesDiagnostic.TechnicalDetails"/>. The result is never a
/// portable comparison value; only the diagnostic phase, code, and structured
/// fields are normative.
/// </summary>
internal static class GesRuntimeExceptionText
{
    /// <summary>
    /// Describes an unexpected exception, including its type, message, and stack
    /// trace, for logging and development diagnosis.
    /// </summary>
    /// <param name="exception">The caught exception.</param>
    /// <returns>Non-normative, platform-specific exception text.</returns>
    internal static string Describe(Exception exception) => exception.ToString();
}

/// <summary>
/// Base class of exceptions that carry a runtime <see cref="GesDiagnostic"/> and end the current handler with that diagnostic.
/// The exception message is the diagnostic's message.
/// </summary>
public abstract class GesFatalRuntimeException : Exception
{
    /// <summary>Creates the exception for a diagnostic.</summary>
    /// <param name="diagnostic">The runtime diagnostic to report.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="diagnostic"/> is null.</exception>
    protected GesFatalRuntimeException(GesDiagnostic diagnostic) : base(RequireDiagnostic(diagnostic).Message)
    {
        Diagnostic = diagnostic;
    }

    /// <summary>Creates the exception for a diagnostic with an underlying cause.</summary>
    /// <param name="diagnostic">The runtime diagnostic to report.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="diagnostic"/> is null.</exception>
    protected GesFatalRuntimeException(GesDiagnostic diagnostic, Exception? innerException) : base(RequireDiagnostic(diagnostic).Message, innerException)
    {
        Diagnostic = diagnostic;
    }

    /// <summary>
    /// Gets the runtime diagnostic that this exception reports.
    /// </summary>
    public GesDiagnostic Diagnostic { get; }

    private static GesDiagnostic RequireDiagnostic(GesDiagnostic? diagnostic)
        => diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
}

/// <summary>
/// A deliberate, portable runtime fault that an extension function, native handler, external-type
/// constructor, or <see cref="IGesExternalValue"/> implementation throws
/// to report a defined failure. It ends the current handler with a diagnosable
/// runtime error instead of silently evaluating to <c>nothing</c>; the host remains
/// reusable for subsequently enqueued messages, as for any other runtime error.
/// </summary>
/// <remarks>
/// This is distinct from an unanticipated exception raised by a bug in the same
/// callback: that case is reported as <see cref="GesDiagnosticCodes.RuntimeExtensionCallFailed"/>,
/// <see cref="GesDiagnosticCodes.RuntimeExternalConstructorFailed"/>,
/// <see cref="GesDiagnosticCodes.RuntimeExternalFieldAccessFailed"/>, or
/// <see cref="GesDiagnosticCodes.RuntimeNativeHandlerFailure"/> and
/// never requires this type.
/// </remarks>
public sealed class GesExtensionFaultException : GesFatalRuntimeException
{
    /// <summary>
    /// Creates a deliberate runtime fault with a caller-chosen code.
    /// </summary>
    /// <param name="code">
    /// A stable code in the caller's own namespace, for example <c>"myExtension.outOfStock"</c>.
    /// It must not be empty or consist only of whitespace.
    /// It must not start with the reserved <c>"runtime."</c> prefix used by internally
    /// raised runtime diagnostics.
    /// </param>
    /// <param name="message">A human-readable explanation. It may change and must never decide portable conformance.</param>
    /// <param name="symbol">An optional symbol identifying the failing construct.</param>
    /// <param name="innerException">
    /// An optional original cause. It is never part of the diagnostic's normative
    /// fields; when present, it is rendered into <see cref="GesDiagnostic.TechnicalDetails"/>
    /// only, which is non-normative logging text.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="code"/> or <paramref name="message"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="code"/> is empty, consists only of whitespace, or starts with the reserved <c>runtime.</c> prefix.</exception>
    public GesExtensionFaultException(string code, string message, string? symbol = null, Exception? innerException = null)
        : base(BuildDiagnostic(code, message, symbol, innerException), innerException)
    {
    }

    private static GesDiagnostic BuildDiagnostic(string code, string message, string? symbol, Exception? innerException)
    {
        if (code is null) throw new ArgumentNullException(nameof(code));
        if (message is null) throw new ArgumentNullException(nameof(message));
        if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Extension fault codes must not be empty or whitespace.", nameof(code));
        if (code.StartsWith(GesDiagnosticCodes.RuntimeCodePrefix, StringComparison.Ordinal))
            throw new ArgumentException($"Extension fault codes must not use the reserved '{GesDiagnosticCodes.RuntimeCodePrefix}' prefix.", nameof(code));
        return new GesDiagnostic(
            GesDiagnosticPhase.Runtime,
            code,
            message,
            Symbol: symbol,
            TechnicalDetails: innerException is null ? null : GesRuntimeExceptionText.Describe(innerException));
    }
}

/// <summary>
/// Wraps an unanticipated exception caught at the extension, external-type
/// constructor, or external-value boundary with the failing construct's identity.
/// It is a <see cref="GesFatalRuntimeException"/> so every existing
/// boundary that already special-cases that base type handles it without change.
/// </summary>
internal sealed class GesCallbackFailureException : GesFatalRuntimeException
{
    internal GesCallbackFailureException(string code, string message, string? symbol, Exception innerException)
        : base(BuildDiagnostic(code, message, symbol, innerException), innerException)
    {
    }

    private static GesDiagnostic BuildDiagnostic(string code, string message, string? symbol, Exception innerException)
        => new(
            GesDiagnosticPhase.Runtime,
            code,
            message,
            Symbol: symbol,
            TechnicalDetails: GesRuntimeExceptionText.Describe(innerException));
}

/// <summary>
/// Thrown when a Program cannot be linked to a host, for example because of a missing extension or external type
/// constructor or an exceeded register or call-depth limit. It carries one or more link-phase diagnostics.
/// </summary>
public sealed class GesDynamicLinkException : Exception
{
    // The message stays short for a Program with many call sites; Diagnostics holds them all.
    private const int MaxMessageLocations = 8;

    /// <summary>Creates the exception for a failure with a single diagnostic.</summary>
    /// <param name="diagnostic">The link-phase diagnostic.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="diagnostic"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="diagnostic"/> is not in the link phase.</exception>
    public GesDynamicLinkException(GesDiagnostic diagnostic) : base(BuildMessage([RequireDiagnostic(diagnostic)]))
    {
        if (diagnostic.Phase != GesDiagnosticPhase.Link)
            throw new ArgumentException("A dynamic-link exception requires a link diagnostic.", nameof(diagnostic));
        Diagnostic = diagnostic;
        Diagnostics = [diagnostic];
    }

    /// <summary>
    /// Initializes a new instance for a failure with several diagnostics, such as one per call site of a missing
    /// extension. The exception message names the first locations; it is informative text, not a portable comparison value.
    /// </summary>
    /// <param name="diagnostics">The link diagnostics in source order; at least one.</param>
    public GesDynamicLinkException(IReadOnlyList<GesDiagnostic> diagnostics) : base(BuildMessage(diagnostics))
    {
        var copy = new GesDiagnostic[diagnostics.Count];
        for (var index = 0; index < copy.Length; index++)
        {
            var diagnostic = diagnostics[index] ?? throw new ArgumentException("Diagnostic list contains null.", nameof(diagnostics));
            if (diagnostic.Phase != GesDiagnosticPhase.Link)
                throw new ArgumentException("A dynamic-link exception requires link diagnostics.", nameof(diagnostics));
            copy[index] = diagnostic;
        }

        Diagnostic = copy[0];
        Diagnostics = copy;
    }

    /// <summary>
    /// Gets the first diagnostic of <see cref="Diagnostics"/>.
    /// </summary>
    public GesDiagnostic Diagnostic { get; }

    /// <summary>
    /// Gets every diagnostic of the failure. A failure of an import that the source calls, such as a missing extension,
    /// has one diagnostic per call site with its source location, in source order, when the Program has a SourceMap.
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Diagnostics { get; }

    private static string BuildMessage(IReadOnlyList<GesDiagnostic>? diagnostics)
    {
        if (diagnostics is null) throw new ArgumentNullException(nameof(diagnostics));
        if (diagnostics.Count == 0) throw new ArgumentException("A dynamic-link exception requires at least one diagnostic.", nameof(diagnostics));
        var message = (diagnostics[0] ?? throw new ArgumentException("Diagnostic list contains null.", nameof(diagnostics))).Message;
        var locations = new List<string>();
        var others = 0;
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic?.SourceLocation is not { } location) continue;
            if (locations.Count < MaxMessageLocations) locations.Add(location.ToString());
            else others++;
        }

        if (locations.Count == 0) return message;
        var located = $"{message} at {string.Join(", ", locations)}";
        return others == 0 ? located : $"{located} and {others} more";
    }

    private static GesDiagnostic RequireDiagnostic(GesDiagnostic? diagnostic)
        => diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
}
