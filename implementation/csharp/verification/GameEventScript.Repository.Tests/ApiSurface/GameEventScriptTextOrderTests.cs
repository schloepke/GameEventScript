// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace GameEventScript.Tests.Native.ApiSurface;

/// <summary>
/// Verifies that product sources of both ports order text by Unicode scalar value (specs/Semantics/Determinism.md#text-order),
/// never by UTF-16 code units or Swift's canonical-equivalence order.
/// </summary>
[TestClass]
public sealed class GameEventScriptTextOrderTests
{
    // Ordinal comparers and comparisons that order rather than test equality. Equality through StringComparer.Ordinal stays.
    private static readonly Regex CSharpOrder = new(
        @"string\.CompareOrdinal\((?![^;]*\)\s*[!=]=\s*0)"
        + @"|new Sorted(?:Dictionary|Set|List)<string[^;]*\((?:[^;]*, )?(?:System\.)?StringComparer\.Ordinal\)"
        + @"|^\s*(?:(?:private|internal|public|protected|static|readonly) )*Sorted(?:Dictionary|Set|List)<string[^;=]*> \w+ = new\((?:System\.)?StringComparer\.Ordinal\)"
        + @"|\.Sort\((?:System\.)?StringComparer\.Ordinal\)|\.Sort\(string\.CompareOrdinal\)"
        + @"|Array\.Sort\(\w+, (?:System\.)?StringComparer\.Ordinal\)"
        + @"|(?:OrderBy|OrderByDescending|ThenBy|ThenByDescending)\([^;]*(?:System\.)?StringComparer\.Ordinal\)",
        RegexOptions.CultureInvariant);

    // UTF-16 or GesText-bypassing scalar orders, and String's canonical `<` where it is recognizable: an operator order and a
    // comparison of members that hold names, signatures, labels, text or paths.
    private static readonly Regex SwiftOrder = new(
        @"utf16\.lexicographicallyPrecedes|unicodeScalars\.lexicographicallyPrecedes"
        + @"|\.(?:sorted|sort|min|max)\(by: <\)"
        + @"|(?:\$0|\b[a-z]\w*)\.(?:\w+\.)*(?:name|signature|label|text|path|typeName)\s*<\s*(?:\$1|\b[a-z]\w*)\.",
        RegexOptions.CultureInvariant);

    /// <summary>Verifies the C# product sources, generated code emitted by them included.</summary>
    [TestMethod]
    public void CSharpProductSourcesOrderTextByScalarValue()
    {
        var violations = Violations(TestRepositoryPaths.ProductProjectDirectories.Append(Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Tool", "src")), "*.cs", CSharpOrder);
        Assert.HasCount(0, violations, "Order text with GesText.CompareScalarOrdinal or GesText.ScalarComparer:\n" + string.Join("\n", violations));
    }

    /// <summary>Verifies the Swift library and CLI sources, generated code emitted by them included.</summary>
    [TestMethod]
    public void SwiftProductSourcesOrderTextByScalarValue()
    {
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift");
        var sources = Directory.EnumerateDirectories(swift, "GameEventScript*").Select(package => Path.Combine(package, "Sources")).Where(Directory.Exists);
        var violations = Violations(sources, "*.swift", SwiftOrder);
        Assert.HasCount(0, violations, "Order text with GesText.scalarLess:\n" + string.Join("\n", violations));
    }

    private static List<string> Violations(IEnumerable<string> directories, string pattern, Regex order)
    {
        var violations = new List<string>();
        foreach (var directory in directories.Distinct(StringComparer.Ordinal))
        {
            foreach (var path in Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
                var lines = File.ReadAllLines(path);
                for (var index = 0; index < lines.Length; index++)
                {
                    if (order.IsMatch(lines[index])) violations.Add($"{Path.GetRelativePath(TestRepositoryPaths.Root, path)}:{index + 1}: {lines[index].Trim()}");
                }
            }
        }

        violations.Sort(StringComparer.Ordinal);
        return violations;
    }
}
