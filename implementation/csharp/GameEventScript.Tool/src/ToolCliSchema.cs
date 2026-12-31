// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Tool;

// Written from implementation/schemas/cli/Cli.gess by the C# test GameEventScriptBuiltinSchemaTests with GES_UPDATE_BUILTIN_SCHEMAS=1.
// Do not edit.
internal static class ToolCliSchema
{
    internal const string Text =
        """
        // Copyright 2026 Stephan Schlöpke
        // SPDX-License-Identifier: Apache-2.0
        // The messages of `ges run` (implementation/csharp/GameEventScript.Tool/README.md), which only the CLIs ship. `check`, `compile` and
        // `run` import them as `inbound Main` and `outbound Console by name`.
        module ges.cli

        // Sent once by `ges run`, with the texts of --arg and --args.
        message Main(args: :List(:Text max 65535) max 65535)

        // These print their arguments, any number of any values, so a script imports them `by name`.
        message ConsoleOut()
        message ConsoleErr()

        // Sets the exit code of the CLI; nothing sets it to 0. The argument may stand without its name.
        message ErrorCode(code: :Number integer between 0 and 255 optional)

        messages Console as (ConsoleOut, ConsoleErr, ErrorCode)

        """;
}
