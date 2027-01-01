// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesResolvedDeclaration {
    // The field of a projection of a state that takes the place of a change path or the nearest one above it, through every
    // projection between them, and the leading steps of the path that name that place; nil when the projection does not show it.
    func taking(_ state: GesResolvedDeclaration, _ path: GesChangePath) -> (field: Int, steps: Int)? {
        var nearest: (field: Int, steps: Int)?
        for field in paths.indices {
            let steps = takenSteps(state, field, path)
            if steps > 0 && steps < nearest?.steps ?? .max { nearest = (field, steps) }
        }
        return nearest
    }

    // Whether this projection of a state shows the place of a change path: it takes that place or one above it, by its name,
    // renamed or from inside a Record, through every projection between them.
    func shows(_ state: GesResolvedDeclaration, _ path: GesChangePath) -> Bool { paths.indices.contains { takenSteps(state, $0, path) > 0 } }

    // The leading steps of the path that name the place a field takes; 0 when the path does not lead there. The path may name
    // an element of the taken place itself, but none on the way to it.
    private func takenSteps(_ state: GesResolvedDeclaration, _ field: Int, _ path: GesChangePath) -> Int {
        var segments = paths[field][...]
        var steps = 0
        if let source, source !== state {
            steps = source.takenSteps(state, source.fields.firstIndex { GesText.scalarEqual($0.name, segments[0].name) }!, path)
            if steps == 0 { return 0 }
            segments = segments.dropFirst()
        }
        for segment in segments {
            if steps > path.lastStep || (steps > 0 && path.step(steps - 1).index > 0) || !GesText.scalarEqual(path.step(steps).name, segment.name) { return 0 }
            steps += 1
        }
        return steps
    }
}
