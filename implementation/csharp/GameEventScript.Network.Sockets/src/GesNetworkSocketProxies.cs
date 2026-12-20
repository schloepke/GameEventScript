// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

namespace GameEventScript.Network.Sockets;

// The proxies a WebSocket listener trusts to name their clients (specs/Network.md#trusted-proxies).
internal sealed class GesNetworkSocketProxies
{
    private readonly List<(GesNetworkAddress Address, int Length)> _networks = [];

    // Reads the list: addresses such as `10.0.0.5` and networks such as `10.0.0.0/8`, without ports.
    internal GesNetworkSocketProxies(IEnumerable<string>? trustedProxies)
    {
        foreach (var text in trustedProxies ?? []) _networks.Add(Network(text) ?? throw new ArgumentException($"The trusted proxy '{text}' is no IP address or network.", nameof(trustedProxies)));
    }

    // A network with bits beyond its length is refused: it is more likely a mistyped length than a wish to trust so many
    // addresses. So is a length behind an IPv4 address in IPv6 form, which could count either address's bits.
    private static (GesNetworkAddress Address, int Length)? Network(string? text)
    {
        if (text is null) return null;
        var parts = text.Split('/', 2);
        // A bracket or a single colon belongs to a port.
        var colons = parts[0].Count(character => character == ':');
        if (parts[0].StartsWith('[') || colons == 1) return null;
        if (GesNetworkAddress.Read(parts[0]) is not { } address) return null;
        var bits = address.IsIPv4 ? 32 : 128;
        if (parts.Length == 1) return (address, bits);
        if (address.IsIPv4 && colons > 0 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > bits
            || length.ToString(CultureInfo.InvariantCulture) != parts[1])
            return null;
        return address.Prefix(length) == address ? (address, length) : null;
    }

    internal bool Trusts(GesNetworkAddress address)
    {
        foreach (var (network, length) in _networks)
            if (address.IsIn(network, length)) return true;
        return false;
    }

    // The address of the client whose request arrived from a peer. While the address is a trusted proxy's, the next entry of
    // X-Forwarded-For from the right, which that proxy wrote, names the one before it; reading stops at the first address
    // that is not trusted, so no entry a client wrote itself is reached, and at an entry that is no address.
    internal GesNetworkAddress Client(GesNetworkAddress peer, string request)
    {
        var client = peer;
        if (!Trusts(client)) return client;
        // Several header lines are one list in their order. A name with white space around it is no header name.
        var lines = request.Split("\r\n");
        for (var index = lines.Length - 1; index > 0; index--)
        {
            var line = lines[index];
            var colon = line.IndexOf(':');
            if (colon < 0 || !line.AsSpan(0, colon).Equals("X-Forwarded-For", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var entry in line[(colon + 1)..].Split(',').Reverse())
            {
                if (GesNetworkAddress.Read(entry.AsSpan().Trim(" \t")) is not { } address) return client;
                client = address;
                if (!Trusts(client)) return client;
            }
        }

        return client;
    }

    // The address and port of a socket's end point; null without an IP address.
    internal static GesNetworkAddress? Address(EndPoint? endPoint)
    {
        if (endPoint is not IPEndPoint ip) return null;
        Span<byte> bytes = stackalloc byte[16];
        return ip.Address.TryWriteBytes(bytes, out var length) ? new GesNetworkAddress(bytes[..length], ip.Port) : null;
    }
}
