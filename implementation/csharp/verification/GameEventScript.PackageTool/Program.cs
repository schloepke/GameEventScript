// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GameEventScript.PackageTool;

internal static class Program
{
    private const string RuntimePackage = "GameEventScript.Runtime";
    private const string SyntaxPackage = "GameEventScript.Syntax";
    private const string NetworkPackage = "GameEventScript.Network";
    // Every entry takes one timestamp: the commit time that the caller passes, or 2000-01-01 without one. A newer commit gives
    // newer files, so that a build copying a package's DLL by date and size replaces the old one; one commit packs alike.
    // A ZIP time has no time zone: the UTC clock time is written, and extraction reads it as local clock time, which shifts
    // every package's files by the same offset on one machine, so a newer commit still gives newer files there.
    private static DateTimeOffset CanonicalTimestamp = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly PackageDefinition[] Packages =
    [
        new(SyntaxPackage, []),
        new(RuntimePackage, [SyntaxPackage]),
        new("GameEventScript.Compiler", [RuntimePackage, SyntaxPackage]),
        new("GameEventScript.CSharpBridge", [RuntimePackage, SyntaxPackage]),
        new("GameEventScript.Generator", [RuntimePackage, SyntaxPackage]),
        new(NetworkPackage, [RuntimePackage, SyntaxPackage]),
        new("GameEventScript.Network.Sockets", [NetworkPackage, RuntimePackage, SyntaxPackage], "net8.0")
    ];

    private static int Main(string[] arguments)
    {
        try
        {
            if (arguments.Length is not (4 or 5) || arguments[0] != "prepare")
                throw new ArgumentException("Usage: prepare <package-directory> <version> <repository-root> [<unix-seconds>]");
            if (arguments.Length == 5) CanonicalTimestamp = Timestamp(arguments[4]);

            var packageDirectory = Path.GetFullPath(arguments[1]);
            var version = arguments[2];
            var repositoryRoot = Path.GetFullPath(arguments[3]);
            foreach (var package in Packages)
            {
                Normalize(Path.Combine(packageDirectory, $"{package.Id}.{version}.nupkg"));
                Normalize(Path.Combine(packageDirectory, $"{package.Id}.{version}.snupkg"));
            }

            foreach (var package in Packages) Verify(packageDirectory, version, repositoryRoot, package);
            Console.WriteLine($"Prepared and verified {Packages.Length} NuGet packages and {Packages.Length} symbol packages.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    // A ZIP time has two-second resolution and covers 1980 to 2107, so the time is rounded down to an even second there.
    private static DateTimeOffset Timestamp(string text)
    {
        if (!long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            throw new ArgumentException($"The timestamp '{text}' is no count of Unix seconds.");
        var time = DateTimeOffset.FromUnixTimeSeconds(seconds - (seconds % 2));
        if (time.Year is < 1980 or > 2107) throw new ArgumentException($"The timestamp '{text}' lies outside the ZIP range from 1980 to 2107.");
        return time;
    }

    private static void Normalize(string packagePath)
    {
        if (!File.Exists(packagePath)) throw new FileNotFoundException("Expected package was not produced.", packagePath);
        var entries = ReadEntries(packagePath);
        if (entries.Any(entry => string.Equals(entry.Name, ".signature.p7s", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Signed package '{packagePath}' cannot be normalized. Signing must happen after canonical packaging.");

        var coreProperties = entries.Where(entry => entry.Name.StartsWith("package/services/metadata/core-properties/", StringComparison.Ordinal) && entry.Name.EndsWith(".psmdcp", StringComparison.Ordinal)).ToArray();
        if (coreProperties.Length != 1) throw new InvalidDataException($"Package '{packagePath}' must contain exactly one NuGet core-properties part.");

        var oldCorePropertiesName = coreProperties[0].Name;
        const string canonicalCorePropertiesName = "package/services/metadata/core-properties/core.psmdcp";
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Name == oldCorePropertiesName) entries[index] = entry with { Name = canonicalCorePropertiesName };
            else if (entry.Name == "_rels/.rels") entries[index] = entry with { Content = NormalizeRelationships(entry.Content) };
        }

        if (entries.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count() != entries.Count)
            throw new InvalidDataException($"Canonicalization would create duplicate entries in '{packagePath}'.");

        var temporaryPath = packagePath + ".canonical.tmp";
        if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        try
        {
            using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Utf8))
            {
                foreach (var source in entries.OrderBy(entry => entry.Name, StringComparer.Ordinal))
                {
                    var destination = archive.CreateEntry(source.Name, CompressionLevel.Optimal);
                    destination.LastWriteTime = CanonicalTimestamp;
                    using var stream = destination.Open();
                    stream.Write(source.Content);
                }
            }

            File.Move(temporaryPath, packagePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static byte[] NormalizeRelationships(byte[] content)
    {
        var document = ParseXml(content);
        var relationships = document.Root?.Elements().Where(element => element.Name.LocalName == "Relationship").OrderBy(element => (string?)element.Attribute("Target"), StringComparer.Ordinal).ToArray()
            ?? throw new InvalidDataException("NuGet relationship document has no root element.");
        var customIndex = 0;
        foreach (var relationship in relationships)
        {
            var type = (string?)relationship.Attribute("Type") ?? string.Empty;
            var target = (string?)relationship.Attribute("Target") ?? string.Empty;
            if (type.EndsWith("/metadata/core-properties", StringComparison.Ordinal))
            {
                relationship.SetAttributeValue("Id", "RCoreProperties");
                relationship.SetAttributeValue("Target", "/package/services/metadata/core-properties/core.psmdcp");
            }
            else if (target.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            {
                relationship.SetAttributeValue("Id", "RManifest");
            }
            else
            {
                relationship.SetAttributeValue("Id", $"R{customIndex++:D4}");
            }
        }

        return SerializeXml(document);
    }

    private static void Verify(string packageDirectory, string version, string repositoryRoot, PackageDefinition package)
    {
        var normalPath = Path.Combine(packageDirectory, $"{package.Id}.{version}.nupkg");
        var symbolPath = Path.Combine(packageDirectory, $"{package.Id}.{version}.snupkg");
        var normalEntries = VerifyCanonicalArchive(normalPath);
        var symbolEntries = VerifyCanonicalArchive(symbolPath);
        var nuspecEntry = RequiredEntry(normalEntries, package.Id + ".nuspec");
        VerifyManifest(ParseXml(nuspecEntry.Content), package, version, requireDistributionMetadata: true);
        VerifyManifest(ParseXml(RequiredEntry(symbolEntries, package.Id + ".nuspec").Content), package, version, requireDistributionMetadata: false);

        AssertBytesEqual(File.ReadAllBytes(Path.Combine(repositoryRoot, "LICENSE")), RequiredEntry(normalEntries, "LICENSE").Content, $"{package.Id} LICENSE");
        AssertBytesEqual(File.ReadAllBytes(Path.Combine(repositoryRoot, "README.md")), RequiredEntry(normalEntries, "README.md").Content, $"{package.Id} README");
        AssertBytesEqual(File.ReadAllBytes(Path.Combine(repositoryRoot, "website/brand/pixel-duo/nuget-icon.png")), RequiredEntry(normalEntries, "icon.png").Content, $"{package.Id} icon");

        var libraryDirectory = $"lib/{package.Framework}/";
        var libraryPrefix = libraryDirectory + package.Id;
        var assembly = RequiredEntry(normalEntries, libraryPrefix + ".dll").Content;
        _ = RequiredEntry(normalEntries, libraryPrefix + ".xml");
        var packagedAssemblies = normalEntries.Where(entry => entry.Name.StartsWith("lib/", StringComparison.Ordinal) && entry.Name.EndsWith(".dll", StringComparison.Ordinal)).ToArray();
        if (packagedAssemblies.Length != 1 || packagedAssemblies[0].Name != libraryPrefix + ".dll")
            throw new InvalidDataException($"Package '{package.Id}' must contain only its own runtime assembly.");
        VerifyAssemblyReferences(package, assembly);

        var pdb = RequiredEntry(symbolEntries, libraryPrefix + ".pdb").Content;
        if (pdb.Length < 4 || pdb[0] != (byte)'B' || pdb[1] != (byte)'S' || pdb[2] != (byte)'J' || pdb[3] != (byte)'B')
            throw new InvalidDataException($"Symbol package for '{package.Id}' does not contain a portable PDB.");
    }

    private static List<PackageEntry> VerifyCanonicalArchive(string packagePath)
    {
        var entries = ReadEntries(packagePath);
        var names = entries.Select(entry => entry.Name).ToArray();
        if (!names.SequenceEqual(names.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
            throw new InvalidDataException($"Package '{packagePath}' does not use canonical entry order.");
        if (entries.Any(entry => entry.Timestamp.DateTime != CanonicalTimestamp.DateTime))
            throw new InvalidDataException($"Package '{packagePath}' does not use the canonical ZIP timestamp.");
        if (!names.Contains("package/services/metadata/core-properties/core.psmdcp", StringComparer.Ordinal))
            throw new InvalidDataException($"Package '{packagePath}' does not use the canonical core-properties path.");
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new InvalidDataException($"Package '{packagePath}' contains duplicate ZIP entries.");
        return entries;
    }

    private static void VerifyManifest(XDocument document, PackageDefinition package, string version, bool requireDistributionMetadata)
    {
        var metadata = document.Descendants().Single(element => element.Name.LocalName == "metadata");
        string Value(string name) => metadata.Elements().Single(element => element.Name.LocalName == name).Value;
        if (Value("id") != package.Id) throw new InvalidDataException($"Unexpected package ID in manifest for '{package.Id}'.");
        if (Value("version") != version) throw new InvalidDataException($"Unexpected version in manifest for '{package.Id}'.");
        if (requireDistributionMetadata && Value("license") != "Apache-2.0") throw new InvalidDataException($"Unexpected license in manifest for '{package.Id}'.");
        if (requireDistributionMetadata && Value("readme") != "README.md") throw new InvalidDataException($"Unexpected README in manifest for '{package.Id}'.");
        if (requireDistributionMetadata && Value("icon") != "icon.png") throw new InvalidDataException($"Unexpected icon in manifest for '{package.Id}'.");
        var repository = metadata.Elements().Single(element => element.Name.LocalName == "repository");
        if (repository.Attribute("url")?.Value != "https://github.com/schloepke/GameEventScript" || repository.Attribute("type")?.Value != "git")
            throw new InvalidDataException($"Unexpected repository metadata in manifest for '{package.Id}'.");

        var dependencies = metadata.Descendants().Where(element => element.Name.LocalName == "dependency").ToArray();
        var dependencyIds = dependencies.Select(dependency => dependency.Attribute("id")?.Value).OrderBy(id => id, StringComparer.Ordinal);
        if (!dependencyIds.SequenceEqual(package.Dependencies.OrderBy(id => id, StringComparer.Ordinal), StringComparer.Ordinal))
            throw new InvalidDataException($"Package '{package.Id}' has an unexpected dependency set; expected: {string.Join(", ", package.Dependencies)}.");
        if (dependencies.Any(dependency => dependency.Attribute("version")?.Value is not { } range || (range != version && range != $"[{version}, )")))
            throw new InvalidDataException($"Package '{package.Id}' must use dependency version '{version}'.");
    }

    private static void VerifyAssemblyReferences(PackageDefinition package, byte[] assembly)
    {
        using var stream = new MemoryStream(assembly, writable: false);
        using var peReader = new PEReader(stream);
        var metadata = peReader.GetMetadataReader();
        foreach (var handle in metadata.AssemblyReferences)
        {
            var reference = metadata.GetAssemblyReference(handle);
            var name = metadata.GetString(reference.Name);
            if (name.StartsWith("StepH.GameEventScript", StringComparison.Ordinal))
                throw new InvalidDataException($"Package assembly '{package.Id}' references the former package identity '{name}'.");
            if (name.StartsWith("GameEventScript", StringComparison.Ordinal) && !package.Dependencies.Contains(name, StringComparer.Ordinal))
                throw new InvalidDataException($"Package assembly '{package.Id}' unexpectedly references '{name}'.");
            if (name.StartsWith("Beamable", StringComparison.Ordinal) || name.StartsWith("Unity", StringComparison.Ordinal))
                throw new InvalidDataException($"Package assembly '{package.Id}' unexpectedly references '{name}'.");
        }
    }

    private static List<PackageEntry> ReadEntries(string packagePath)
    {
        var entries = new List<PackageEntry>();
        using var input = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: Utf8);
        foreach (var entry in archive.Entries)
        {
            using var source = entry.Open();
            using var content = new MemoryStream(checked((int)entry.Length));
            source.CopyTo(content);
            entries.Add(new PackageEntry(entry.FullName, content.ToArray(), entry.LastWriteTime));
        }

        return entries;
    }

    private static PackageEntry RequiredEntry(IEnumerable<PackageEntry> entries, string name)
        => entries.SingleOrDefault(entry => entry.Name == name) ?? throw new InvalidDataException($"Required package entry '{name}' is missing.");

    private static XDocument ParseXml(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static byte[] SerializeXml(XDocument document)
    {
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = Utf8, Indent = false, NewLineChars = "\n", OmitXmlDeclaration = document.Declaration is null })) document.Save(writer);
        return output.ToArray();
    }

    private static void AssertBytesEqual(byte[] expected, byte[] actual, string name)
    {
        if (!expected.AsSpan().SequenceEqual(actual)) throw new InvalidDataException($"Packaged {name} differs from the repository file.");
    }

    // Framework is the package's only lib folder: the portable libraries target netstandard2.1, socket transports net8.0.
    private sealed record PackageDefinition(string Id, string[] Dependencies, string Framework = "netstandard2.1");
    private sealed record PackageEntry(string Name, byte[] Content, DateTimeOffset Timestamp);
}
