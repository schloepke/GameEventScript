// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The plans of one host's projections of lazy Records, one per projection for the last wider shape it projected. The host
// keeps them, because the schema declarations they belong to are shared between hosts that may run on other threads.
final class GesProjectedRecordPlans {
    private var plans: [ObjectIdentifier: GesProjectedRecordPlan] = [:]

    func plan(_ projection: GesResolvedDeclaration, _ wider: GesRecordShape) -> GesProjectedRecordPlan {
        let key = ObjectIdentifier(projection)
        if let plan = plans[key], plan.projection === projection, plan.wider === wider { return plan }
        let plan = GesProjectedRecordPlan(projection, wider)
        plans[key] = plan
        return plan
    }
}

// The lazy form of an unfiltered projection of one lazy Record shape (specs/HostRuntime.md#lazy-records): the projection's
// shape and, per taken field, the wider field it reads or the path it walks.
final class GesProjectedRecordPlan {
    // The projection, held so that its identifier names no other declaration while the plan lives.
    let projection: GesResolvedDeclaration
    // The shape of the lazy Records the plan projects.
    let wider: GesRecordShape
    // The shape of the projected Records.
    let shape: GesRecordShape
    // Per taken field the wider field a one-segment path reads, -1 for a longer path or a field the wider shape lacks.
    let indexes: [Int]
    // Whether a taken field walks a path of more than one segment.
    let walks: Bool

    init(_ projection: GesResolvedDeclaration, _ wider: GesRecordShape) {
        self.projection = projection
        self.wider = wider
        var names: [String] = []
        var kinds: [GesRecordFieldKind] = []
        var indexes: [Int] = []
        var walks = false
        for (field, path) in zip(projection.fields, projection.paths) {
            names.append(field.name)
            if path.count == 1 {
                let source = wider.index(of: path[0].name) ?? -1
                indexes.append(source)
                // A field the wider Record keeps reads from its cell without allocating, as a plain field does.
                kinds.append(source < 0 || wider.fieldKinds[source] == .cached ? .plain : wider.fieldKinds[source])
                continue
            }
            // A longer path is walked once when the Record is created and kept.
            indexes.append(-1)
            kinds.append(.nested)
            walks = true
        }
        self.indexes = indexes
        self.walks = walks
        // The projection's field names are unique and match its kinds, so the shape is valid.
        shape = try! GesRecordShape(typeName: projection.name, fieldNames: names, fieldKinds: kinds)
    }

    // The projection of a lazy Record of the projection's source as a lazy Record that reads the wider one's fields and
    // charges its host; nil when a path ends in a stored Nothing, which only the eager Record keeps.
    static func project(_ projection: GesResolvedDeclaration, _ wider: GesLazyRecord, _ plans: GesProjectedRecordPlans) throws -> GesValue? {
        let plan = plans.plan(projection, wider.shape)
        var walked: [GesValue] = plan.walks ? Array(repeating: .nothing, count: plan.indexes.count) : []
        var present = 0
        for index in plan.indexes.indices {
            let source = plan.indexes[index]
            if source >= 0 {
                if !wider.readField(source).isPlainNothing { present += 1 }
                continue
            }
            let path = projection.paths[index]
            if !plan.walks || path.count < 2 { continue }
            guard let value = try walk(path, wider) else { return nil }
            walked[index] = value
            if !value.isPlainNothing { present += 1 }
        }
        return .record(GesProjectedRecordSource(plan, wider, walked, present), chargingTo: wider)
    }

    // The value at the end of a path, Nothing when a Record on the way is absent or Nothing; nil when the last segment holds a
    // stored Nothing. Reads by name without building maps.
    private static func walk(_ path: [GesResolvedField], _ wider: GesLazyRecord) throws -> GesValue? {
        var current = wider.field(named: path[0].name)
        if current.isNothing { return .nothing }
        for segment in 1..<path.count {
            let found: GesValue?
            if let lazy = current.lazyRecord {
                let value = lazy.field(named: path[segment].name)
                found = value.isPlainNothing ? nil : value
            } else if let map = current.asMap {
                found = map.get(path[segment].name)
            } else {
                throw GesWireError(code: GesWireError.typeMismatch, path: path[..<segment].map(\.name).joined(separator: "."))
            }
            guard let found else { return .nothing }
            if segment == path.count - 1 { return found.isPlainNothing ? nil : found }
            if found.isNothing { return .nothing }
            current = found
        }
        return current
    }
}

// The fields of a projected lazy Record: one-segment paths read the wider lazy Record, longer ones were walked at creation.
final class GesProjectedRecordSource: GesRecordSource {
    private let plan: GesProjectedRecordPlan
    private let wider: GesLazyRecord
    private let walked: [GesValue]
    let presentFieldCount: Int

    init(_ plan: GesProjectedRecordPlan, _ wider: GesLazyRecord, _ walked: [GesValue], _ present: Int) {
        self.plan = plan
        self.wider = wider
        self.walked = walked
        presentFieldCount = present
    }

    var shape: GesRecordShape { plan.shape }

    func field(_ index: Int) -> GesValue {
        let source = plan.indexes[index]
        if source >= 0 { return wider.readField(source) }
        return walked.isEmpty ? .nothing : walked[index]
    }
}
