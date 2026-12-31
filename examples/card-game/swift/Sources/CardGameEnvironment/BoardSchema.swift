// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime

/// The declarations of the board functions, which the compiler needs to accept their calls. `environment/board.gess` holds the same
/// text for `ges check` and for readers; a test keeps both equal.
public enum BoardSchema {
    /// The schema source, without the file's header comment.
    public static let source = """
        module cards.board

        extension :board {
          // Setup and changes of the table.
          function create(setup: :Map) → :Nothing
          function draw(source: :Tag, destination: :Tag) → :Map optional
          function take(source: :Tag, destination: :Tag, count: :Number integer) → :List(:Map)
          function move(card: :Number integer, source: :Tag, destination: :Tag) → :Map
          function movecards(source: :Tag, destination: :Tag, cards: :List(:Number integer)) → :List(:Map)
          function setorder(zone: :Tag, cards: :List(:Number integer)) → :Nothing
          function reverse() → :Number integer

          // Cards and zones.
          function cards(zone: :Tag) → :List(:Map)
          function card(id: :Number integer optional) → :Map optional
          function top(zone: :Tag) → :Map optional
          function table() → :List(:Map)
          function zones(player: :Number integer) → :List(:Map)

          // Players and the course of the game.
          function current() → :Number integer optional
          function playercount() → :Number integer
          function players() → :List(:Number integer)
          function next(player: :Number integer) → :Number integer
          function direction() → :Number integer
          function roundnumber() → :Number integer
          function ending() → :Boolean
          function actions(player: :Number integer) → :List
          function lastaction() → :Text

          // Values a script keeps for the game or for one player.
          function state(key: :Tag) → :CardGame_Value optional
          function state(player: :Number integer, key: :Tag) → :CardGame_Value optional
          function setstate(key: :Tag, value: :CardGame_Value optional) → :Nothing
          function setstate(player: :Number integer, key: :Tag, value: :CardGame_Value optional) → :Nothing
        }

        type :CardGame_Value as :Number | :Text | :Boolean | :Tag | :List | :Map

        """

    /// A builder whose sources know the functions of the board and need no `import` of their own.
    /// Throws a schema error if the declarations do not match their grammar.
    public static func makeProgramBuilder() throws -> GesProgramBuilder {
        GesProgramBuilder().withSchemas(try GesSchemaSet(parsing: source)).withImports("cards.board")
    }
}
