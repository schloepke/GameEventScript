// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Tool;

internal static class LspCommand
{
    private const string HelpText = """
Usage:
  dotnet ges lsp

Runs the language server for editors: it speaks the Language Server Protocol over standard
input and output. An editor starts it; see the guide page 'Editor setup'.

The server finds the build.gesd that checks an open file and shows what 'dotnet ges build'
would find, also in texts that are not saved. It reads files, writes none and starts no
program. Standard error has messages about the server itself.

Options:
  --stdio     Accepted, since many editors pass it; the server knows no other way.
  -h, --help  Show this help.
""";

    internal static int Run(string[] arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument is "-h" or "--help")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            if (argument != "--stdio")
            {
                Console.Error.WriteLine($"error cli.usage: Unknown lsp option '{argument}'. Run 'dotnet ges lsp --help' for usage.");
                return 2;
            }
        }

        // Nothing but the protocol may reach the standard output.
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        using var buffered = new BufferedStream(input, 64 * 1024);
        return new LspServer(buffered, output, Program.Version).Run();
    }
}
