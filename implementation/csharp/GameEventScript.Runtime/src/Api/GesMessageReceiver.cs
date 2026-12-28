// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// Takes the messages that an exported function sends when it is called without a host. <see cref="GesContext"/> implements it,
/// so a function that an extension calls can send into the host of the calling script; an application implements it to
/// collect messages without a host.
/// </summary>
/// <remarks>
/// It gets the messages of a call in their order after the function has completed, and none of any other call. The function
/// has its answers by then, so what the methods return is ignored; for a receiver other than a <see cref="GesContext"/> each
/// send of a function yields <c>true</c>. An exception leaves the call, and the messages behind it are lost.
/// </remarks>
public interface IGesMessageReceiver
{
    /// <summary>Takes a message the function sent with <c>emit</c>.</summary>
    /// <param name="message">The immutable message.</param>
    /// <returns>Whether the message was accepted.</returns>
    bool Emit(GameEventScriptMessage message);

    /// <summary>Takes a message the function sent with <c>publish</c>.</summary>
    /// <param name="message">The immutable message.</param>
    /// <returns>The local and outbound acceptance.</returns>
    GesPublishResult Publish(GameEventScriptMessage message);
}
