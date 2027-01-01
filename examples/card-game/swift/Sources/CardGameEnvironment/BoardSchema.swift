// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime

/// The declarations of the board's functions and messages, which the compiler checks every script against. `environment/board.gess`
/// holds the same text for `ges check` and for readers; a test keeps both equal.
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

        // What the table tells a script, which handles what its game needs, such as `on BeginTurn(player)`.
        message PrepareGame(players: :List(:Number integer))
        message BeginRound(number: :Number integer, players: :List(:Number integer))
        message BeginTurn(player: :Number integer)
        message EndTurn(player: :Number integer)
        message EndRound(number: :Number integer, players: :List(:Number integer))

        // Goes both ways: a script asks for the end with `EndGame()`, then the table sends `EndGame(players)`.
        message EndGame(players: :List(:Number integer) optional)

        messages BoardEvents as (PrepareGame, BeginRound, BeginTurn, EndTurn, EndRound, EndGame)

        // Offers to a player. An action is a map, `Action(spec: [...])`, or has its fields as arguments in this order, with either `label`
        // or `button` and one of `area`, `cards` and `zone`.
        message Action(
          spec: :Map optional, action: :Tag optional, label: :Text optional, button: :Text optional,
          optional: :Boolean optional, finishTurn: :Boolean optional,
          consumable: :Number integer between 1 and 1000 | :ActionUse optional,
          handler: :Handler optional, area: :Number integer | :Tag optional, cards: :List(:Number integer) optional, zone: :Tag optional
        )
        message ActionGroup(spec: :Map)
        message SetActionCards(action: :Tag, cards: :List(:Number integer))
        message ClearActions(actions: :List(:Map) optional)

        // The answer to a chosen action, with the number its handler got as `action`.
        message Complete(action: :Number integer)
        message Reject(action: :Number integer, reason: :Text)
        message ConsumeAction(action: :Number integer)

        // The course of the game. `NextPlayersTurn` takes one of its arguments or none.
        message NextPlayersTurn(nextPlayer: :Number integer optional, repeatTurnForPlayer: :Boolean optional)
        message NextRound()
        message Finish(winners: :List(:Number integer))

        // Texts on the table. `NoticeTable` takes a text, with one of its two flags or none, or `pop` alone.
        message Notice(_ text: :Text, title: :Text optional)
        message NoticeTable(_ text: :Text optional, pushOld: :Boolean optional, stackClear: :Boolean optional, pop: :Boolean optional)
        message PlayerBadge(_ text: :Text, player: :Number integer, color: :BadgeColor optional)
        message ZoneBadge(_ text: :Text, zone: :Tag, color: :BadgeColor optional)
        message TableBadge(_ text: :Text, color: :BadgeColor optional)

        tags :ActionUse as (#auto, #manual, #never)
        tags :BadgeColor as (#green, #red, #yellow, #blue, #gray)

        messages BoardCommands as (
          Action, ActionGroup, SetActionCards, ClearActions, Complete, Reject, ConsumeAction, NextPlayersTurn, NextRound, EndGame, Finish,
          Notice, NoticeTable, PlayerBadge, ZoneBadge, TableBadge
        )

        // The imports of every script of the table.
        imports CardRules {
          cards.board
          inbound BoardEvents
          outbound BoardCommands
        }

        """

    /// The declarations, read once for all scripts of the process.
    public static let schemas = try! GesSchemaSet(parsing: source)

    /// The messages the board takes, by which it checks the labels of each one it gets.
    static let commands = try! schemas.schema("BoardCommands")

    /// A builder whose scripts know the functions and messages of the board without an `import` of their own. A handler nothing
    /// reaches and a message nothing takes are errors, because the schema declares everything the board sends and takes.
    public static func makeProgramBuilder() throws -> GesProgramBuilder {
        try GesProgramBuilder().withSchemas(schemas).withImports("CardRules").withMessageStrictness(.error)
    }
}
