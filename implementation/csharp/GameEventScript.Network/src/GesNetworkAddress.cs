// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Network;

/// <summary>
/// An IPv4 or IPv6 address with a port, as a transport names the other side (specs/Network.md#client-addresses). An IPv4 address
/// mapped into IPv6 (<c>::ffff:203.0.113.7</c>) is the IPv4 address, so one client has one address however a server listens.
/// Addresses compare and hash by value, the port included. The default value is <c>0.0.0.0</c> without a port.
/// </summary>
public readonly struct GesNetworkAddress : IEquatable<GesNetworkAddress>
{
    // The address as a number: IPv4 in the low 32 bits of _low, IPv6 in both words, most significant first.
    private readonly ulong _high;
    private readonly ulong _low;
    private readonly ushort _port;
    private readonly bool _isIPv6;

    private GesNetworkAddress(ulong high, ulong low, bool isIPv6, ushort port)
    {
        // An IPv4 address mapped into IPv6 is the IPv4 address.
        var mapped = isIPv6 && high == 0 && low >> 32 == 0xFFFF;
        _high = high;
        _low = mapped ? low & 0xFFFFFFFF : low;
        _isIPv6 = isIPv6 && !mapped;
        _port = port;
    }

    /// <summary>Creates an address from its bytes.</summary>
    /// <param name="bytes">The 4 bytes of an IPv4 or the 16 bytes of an IPv6 address, most significant first.</param>
    /// <param name="port">The port, 0 to 65535; 0 means that it is unknown.</param>
    /// <exception cref="ArgumentException"><paramref name="bytes"/> holds neither 4 nor 16 bytes.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is outside 0 to 65535.</exception>
    public GesNetworkAddress(ReadOnlySpan<byte> bytes, int port = 0)
        : this(
            bytes.Length == 16 ? BinaryPrimitives.ReadUInt64BigEndian(bytes) : 0,
            bytes.Length switch
            {
                4 => BinaryPrimitives.ReadUInt32BigEndian(bytes),
                16 => BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]),
                _ => throw new ArgumentException("An address has 4 or 16 bytes.", nameof(bytes)),
            },
            bytes.Length == 16,
            port is >= 0 and <= 65535 ? (ushort)port : throw new ArgumentOutOfRangeException(nameof(port)))
    {
    }

    /// <summary>Gets whether the address is an IPv4 address, also one that was mapped into IPv6; otherwise it is an IPv6 address.</summary>
    public bool IsIPv4 => !_isIPv6;

    /// <summary>Gets the port, or 0 when it is unknown.</summary>
    public int Port => _port;

    /// <summary>Gets the address without its port, the key of a limit or a ban per address.</summary>
    public GesNetworkAddress WithoutPort => new(_high, _low, _isIPv6, 0);

    /// <summary>Gets the bytes of the address, most significant first: 4 for IPv4 and 16 for IPv6.</summary>
    public GesReadOnlyArray<byte> Bytes
    {
        get
        {
            var bytes = new byte[_isIPv6 ? 16 : 4];
            for (var index = 0; index < bytes.Length; index++)
                bytes[index] = (byte)((_isIPv6 && index < 8 ? _high : _low) >> (8 * ((bytes.Length - 1 - index) % 8)));
            return new GesReadOnlyArray<byte>(bytes);
        }
    }

    /// <summary>
    /// Gets the network of the address: its first bits, the others 0, without a port. It is the key of a limit or a ban per
    /// network, such as the 64 bits an IPv6 client usually has for itself.
    /// </summary>
    /// <param name="length">The number of bits, 0 to 32 for IPv4 and 0 to 128 for IPv6.</param>
    /// <returns>The network.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is outside the range of the address.</exception>
    public GesNetworkAddress Prefix(int length)
    {
        if (length < 0 || length > (_isIPv6 ? 128 : 32)) throw new ArgumentOutOfRangeException(nameof(length));
        if (!_isIPv6) return new GesNetworkAddress(0, _low & ((0xFFFFFFFFUL << (32 - length)) & 0xFFFFFFFF), false, 0);
        var high = length >= 64 ? _high : _high & ~(ulong.MaxValue >> length);
        var low = length <= 64 ? 0 : length == 128 ? _low : _low & ~(ulong.MaxValue >> (length - 64));
        return new GesNetworkAddress(high, low, true, 0);
    }

    /// <summary>Tells whether the address is in a network, such as <c>10.0.0.0</c> with 8 bits. Ports do not count.</summary>
    /// <param name="network">An address of the network.</param>
    /// <param name="length">The number of bits the addresses of the network share, 0 to 32 for IPv4 and 0 to 128 for IPv6.</param>
    /// <returns>Whether the first bits are the same; false when one address is IPv4 and the other IPv6.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is outside the range of <paramref name="network"/>.</exception>
    public bool IsIn(GesNetworkAddress network, int length)
    {
        var expected = network.Prefix(length);
        return _isIPv6 == network._isIPv6 && Prefix(length).Equals(expected);
    }

    /// <summary>
    /// Reads an address from text: an IPv4 address such as <c>203.0.113.7</c> or an IPv6 address of RFC 4291 such as
    /// <c>2001:db8::1</c>, optionally in brackets, and a port after a colon, for IPv6 only with brackets:
    /// <c>203.0.113.7:4711</c>, <c>[2001:db8::1]:4711</c>. White space, zone ids, host names and leading zeros in an IPv4
    /// address or a port are invalid.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The address; its port is 0 when the text names none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException">The text is no address.</exception>
    public static GesNetworkAddress Parse(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return Read(text.AsSpan()) ?? throw new FormatException("The text is no IP address.");
    }

    // The address the text spells, or null when it is none.
    internal static GesNetworkAddress? Read(ReadOnlySpan<char> text)
    {
        ushort port = 0;
        if (text.Length > 0 && text[0] == '[')
        {
            var close = text.IndexOf(']');
            if (close < 0) return null;
            var after = text[(close + 1)..];
            if (after.Length > 0 && (after[0] != ':' || !Number(after[1..], 65535, out port))) return null;
            return ReadIPv6(text[1..close], out var high, out var low) ? new GesNetworkAddress(high, low, true, port) : null;
        }

        var colon = text.IndexOf(':');
        if (colon >= 0 && text[(colon + 1)..].IndexOf(':') >= 0)
            return ReadIPv6(text, out var high, out var low) ? new GesNetworkAddress(high, low, true, 0) : null;
        if (colon >= 0 && !Number(text[(colon + 1)..], 65535, out port)) return null;
        return ReadIPv4(colon < 0 ? text : text[..colon], out var address) ? new GesNetworkAddress(0, address, false, port) : null;
    }

    private static bool ReadIPv4(ReadOnlySpan<char> text, out uint address)
    {
        address = 0;
        for (var part = 0; part < 4; part++)
        {
            var dot = text.IndexOf('.');
            if (dot < 0 != (part == 3) || !Number(dot < 0 ? text : text[..dot], 255, out var value)) return false;
            address = address << 8 | value;
            text = text[(dot + 1)..];
        }

        return true;
    }

    // Eight groups of one to four hexadecimal digits, of which one `::` may replace one or more zero groups and an IPv4
    // address the last two.
    private static bool ReadIPv6(ReadOnlySpan<char> text, out ulong high, out ulong low)
    {
        high = low = 0;
        Span<ushort> groups = stackalloc ushort[8];
        groups.Clear();
        var count = 0;
        // The number of groups before the `::`, or -1 without one.
        var gap = -1;
        if (text.Length >= 2 && text[0] == ':' && text[1] == ':')
        {
            gap = 0;
            text = text[2..];
        }

        while (text.Length > 0)
        {
            var colon = text.IndexOf(':');
            var group = colon < 0 ? text : text[..colon];
            if (colon < 0 && group.IndexOf('.') >= 0)
            {
                if (count > 6 || !ReadIPv4(group, out var address)) return false;
                groups[count++] = (ushort)(address >> 16);
                groups[count++] = (ushort)address;
                break;
            }

            if (count == 8 || group.Length is 0 or > 4) return false;
            var value = 0;
            foreach (var digit in group)
            {
                var number = digit switch
                {
                    >= '0' and <= '9' => digit - '0',
                    >= 'a' and <= 'f' => digit - 'a' + 10,
                    >= 'A' and <= 'F' => digit - 'A' + 10,
                    _ => -1,
                };
                if (number < 0) return false;
                value = value << 4 | number;
            }

            groups[count++] = (ushort)value;
            if (colon < 0) break;
            text = text[(colon + 1)..];
            if (text.Length == 0) return false;
            if (text[0] != ':') continue;
            if (gap >= 0) return false;
            gap = count;
            text = text[1..];
        }

        if (gap < 0 ? count != 8 : count > 7) return false;
        var tail = gap < 0 ? 0 : count - gap;
        for (var index = 0; index < 8; index++)
        {
            var group = index < count - tail ? groups[index] : index >= 8 - tail ? groups[index - 8 + count] : (ushort)0;
            if (index < 4) high = high << 16 | group;
            else low = low << 16 | group;
        }

        return true;
    }

    // A decimal number without a sign or leading zeros.
    private static bool Number(ReadOnlySpan<char> text, int maximum, out ushort number)
    {
        number = 0;
        if (text.Length is 0 or > 5 || text.Length > 1 && text[0] == '0') return false;
        var value = 0;
        foreach (var digit in text)
        {
            if (digit is < '0' or > '9') return false;
            value = value * 10 + (digit - '0');
        }

        if (value > maximum) return false;
        number = (ushort)value;
        return true;
    }

    /// <inheritdoc/>
    public bool Equals(GesNetworkAddress other) => _high == other._high && _low == other._low && _isIPv6 == other._isIPv6 && _port == other._port;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GesNetworkAddress other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_high, _low, _isIPv6, _port);

    /// <summary>Tells whether two addresses and their ports are the same.</summary>
    /// <param name="left">The first address.</param>
    /// <param name="right">The second address.</param>
    /// <returns>Whether they are the same.</returns>
    public static bool operator ==(GesNetworkAddress left, GesNetworkAddress right) => left.Equals(right);

    /// <summary>Tells whether two addresses or their ports differ.</summary>
    /// <param name="left">The first address.</param>
    /// <param name="right">The second address.</param>
    /// <returns>Whether they differ.</returns>
    public static bool operator !=(GesNetworkAddress left, GesNetworkAddress right) => !left.Equals(right);

    /// <summary>
    /// Writes the address as text that <see cref="Parse"/> reads, IPv6 in the form of RFC 5952, with the port when it is
    /// known: <c>203.0.113.7:4711</c>, <c>[2001:db8::1]:4711</c>, <c>2001:db8::1</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        if (!_isIPv6)
        {
            for (var shift = 24; shift >= 0; shift -= 8)
            {
                text.Append(((_low >> shift) & 0xFF).ToString(CultureInfo.InvariantCulture));
                if (shift > 0) text.Append('.');
            }
        }
        else
        {
            if (_port != 0) text.Append('[');
            // `::` replaces the first of the longest runs of at least two zero groups.
            var (start, length) = (8, 1);
            for (var index = 0; index < 8; index++)
            {
                var end = index;
                while (end < 8 && Group(end) == 0) end++;
                if (end - index > length) (start, length) = (index, end - index);
            }

            for (var index = 0; index < 8; index++)
            {
                if (index == start)
                {
                    text.Append("::");
                    index += length - 1;
                    continue;
                }

                if (index > 0 && index != start + length) text.Append(':');
                text.Append(Group(index).ToString("x", CultureInfo.InvariantCulture));
            }

            if (_port != 0) text.Append(']');
        }

        if (_port != 0) text.Append(':').Append(_port.ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private ushort Group(int index) => (ushort)((index < 4 ? _high : _low) >> (48 - index % 4 * 16));
}
