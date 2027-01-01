// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// A `let` bound to a store read of keys, values or entries that only feeds the source of the next statement reads lazily
// (specs/Language.md#lazy-store-reads). Its read is deferred to that source, which the statement evaluates first, so the
// read happens at the same point as at the `let`; any other lowering path materializes the List there instead.
extension GesCompiler {
    func canDeferStoreLet(_ name: String, _ value: GesExpression, _ statements: [GesStatement], _ index: Int) -> Bool {
        guard case .storeRead(_, _, let read) = value.kind, [.keys, .values, .entries].contains(read), index + 1 < statements.count, Self.isSoleLeadingUse(statements[index + 1], name) else { return false }
        for later in statements[(index + 2)...] where Self.mayMention(later, name) { return false }
        return true
    }

    // The deferred read of a let register that one of its uses reaches; lazy only where an iterator consumes it.
    func emitDeferredStoreRead(_ register: Int, _ r: GesRoutinePlan, _ scope: GesScope, iterate: Bool) throws {
        guard let read = r.deferredStoreReads.removeValue(forKey: register) else { return }
        try storeReadExpression(read, register, r, scope, iterate: iterate)
        if iterate { r.lazyStoreSources.insert(register) }
    }

    func requireNoDeferredStoreRead(_ register: Int, _ r: GesRoutinePlan) throws {
        if r.deferredStoreReads[register] != nil { throw invariantViolation("The compiler did not lower the deferred store read of a let binding.", r.location) }
    }

    // The statement's first evaluated expression is the name itself (a for source or the root of a selector chain),
    // and nothing else in it names it.
    static func isSoleLeadingUse(_ statement: GesStatement, _ name: String) -> Bool {
        switch statement.kind {
        case .loop(_, let sequence, let range, let body):
            guard !range, case .name(let source) = sequence.kind, source == name else { return false }
            return !mayMention(body, name)
        case .letBinding(_, let value), .expression(let value):
            guard case .selector = value.kind else { return false }
            return isSoleChainRoot(value, name)
        default: return false
        }
    }

    static func isSoleChainRoot(_ access: GesExpression, _ name: String) -> Bool {
        var current = access
        while case .selector(let target, let selector) = current.kind {
            if mayMention(selector, name) { return false }
            current = target
        }
        if case .name(let root) = current.kind { return root == name }
        return false
    }

    // Conservative: a node this walk does not know may name the binding.
    static func mayMention(_ statements: [GesStatement], _ name: String) -> Bool {
        statements.contains { mayMention($0, name) }
    }

    static func mayMention(_ statement: GesStatement, _ name: String) -> Bool {
        switch statement.kind {
        case .letBinding(_, let value), .expression(let value): return mayMention(value, name)
        case .publish(_, let message, let tags): return mayMention(message, name) || mayMention(tags, name)
        case .condition(let conditions, let yes, let no): return conditions.contains { mayMention($0.value, name) } || mayMention(yes, name) || mayMention(no, name)
        case .loop(_, let sequence, _, let body): return mayMention(sequence, name) || mayMention(body, name)
        case .seeded(let seed, let body): return mayMention(seed, name) || mayMention(body, name)
        case .decision, .error: return false
        case .result(let value): return mayMention(value, name)
        case .refusal(let entry, let place, _): return mayMention(entry, name) || (place ?? []).contains { mayMention($0.index, name) }
        case .transaction(_, let key, let body, _): return mayMention(key, name) || mayMention(body, name)
        case .verb(_, let path, let value): return mayMention(path, name) || mayMention(value, name)
        case .assembly: return true
        }
    }

    static func mayMention(_ expressions: [GesExpression], _ name: String) -> Bool {
        expressions.contains { mayMention($0, name) }
    }

    static func mayMention(_ arguments: [GesArgument], _ name: String) -> Bool {
        arguments.contains { mayMention($0.value, name) }
    }

    static func mayMention(_ expression: GesExpression?, _ name: String) -> Bool {
        guard let expression else { return false }
        switch expression.kind {
        case .name(let identifier): return identifier == name
        case .call(let callee, let arguments): return callee == name || mayMention(arguments, name)
        case .literal, .constant, .handler, .typeValue, .dice, .series: return false
        case .message(_, let arguments), .extensionCall(_, _, let arguments), .constructor(_, let arguments): return mayMention(arguments, name)
        case .list(let items), .intrinsic(_, let items), .combined(_, let items): return mayMention(items, name)
        case .map(let entries), .objectPattern(let entries): return entries.contains { mayMention($0.1, name) }
        case .unary(_, let operand): return mayMention(operand, name)
        case .between(let value, let minimum, let maximum): return mayMention(value, name) || mayMention(minimum, name) || mayMention(maximum, name)
        case .range(let from, let to, let step): return mayMention(from, name) || mayMention(to, name) || mayMention(step, name)
        case .random(let from, let to): return mayMention(from, name) || mayMention(to, name)
        case .seeded(let seed, let body): return mayMention(seed, name) || mayMention(body, name)
        case .generated(_, _, let source, _, let predicate, let projection): return mayMention(source, name) || mayMention(predicate, name) || mayMention(projection, name)
        case .choice(let branches, let otherwise): return branches.contains { mayMention($0.0, name) || mayMention($0.1, name) } || mayMention(otherwise, name)
        case .binary(_, let left, let right): return mayMention(left, name) || mayMention(right, name)
        case .predicate(let value, let predicate): return predicate == name || mayMention(value, name)
        case .check(let value, _), .cast(let value, _), .member(let value, _), .signatureCheck(let value, _, _): return mayMention(value, name)
        case .store(_, let root, let part): return mayMention(root, name) || mayMention(part, name)
        case .storeRead(_, let root, _): return mayMention(root, name)
        case .selector(let target, let selector): return mayMention(target, name) || mayMention(selector, name)
        case .send(_, let message, let tags, let delay, let timer, _): return mayMention(message, name) || mayMention(tags, name) || mayMention(delay, name) || mayMention(timer, name)
        case .watch(let watch): return mayMention(watch.message, name) || mayMention(watch.tags, name) || mayMention(watch.name, name) || mayMention(watch.watched, name)
        case .cancel(_, let timer): return mayMention(timer, name)
        case .subscribe(_, let target): return mayMention(target, name)
        case .fail(let tag, let details): return mayMention(tag, name) || mayMention(details, name)
        case .assembly: return true
        }
    }

    static func mayMention(_ selector: GesSelector, _ name: String) -> Bool {
        switch selector.operation {
        case "hasPattern", "takePattern", "objectMatch": return true
        default: return mayMention(selector.expressions, name) || mayMention(selector.keys, name)
        }
    }
}
