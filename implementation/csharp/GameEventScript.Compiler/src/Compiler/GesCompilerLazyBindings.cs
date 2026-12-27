// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Compiler;

// A `let` bound to a store read of keys, values or entries that only feeds the source of the next statement reads lazily
// (specs/Language.md#lazy-store-reads). Its read is deferred to that source, which the statement evaluates first, so the
// read happens at the same point as at the `let`; any other lowering path materializes the List there instead.
internal static partial class GesCompiler
{
    private sealed partial class BinaryCompiler
    {
        // Let registers whose store read waits for its single use.
        private readonly Dictionary<int, GesStoreReadExpressionNode> _deferredStoreReads = new();

        private bool TryDeferStoreLet(GesLetStatementNode let, IReadOnlyList<GesStatementNode> statements, int index, GesRegisterRef destination)
        {
            if (let.Expression is not GesStoreReadExpressionNode { Selector: GesStoreSelector.Keys or GesStoreSelector.Values or GesStoreSelector.Entries } read ||
                index + 1 >= statements.Count || !IsSoleLeadingUse(statements[index + 1], let.Identifier))
                return false;
            for (var later = index + 2; later < statements.Count; later++)
            {
                if (MayMention(statements[later], let.Identifier)) return false;
            }

            _deferredStoreReads.Add(destination.Id, read);
            return true;
        }

        // The deferred read of a let register that one of its uses reaches; lazy only where an iterator consumes it.
        private void EmitDeferredStoreRead(GesRegisterRef register, LoweringContext context, ExpressionState state, bool iterate)
        {
            if (!_deferredStoreReads.Remove(register.Id, out var read)) return;
            EmitStoreReadInto(read, register, context, state, iterate);
            if (iterate) _lazyStoreSources.Add(register.Id);
        }

        private void RequireNoDeferredStoreRead(GesRegisterRef register)
        {
            if (_deferredStoreReads.ContainsKey(register.Id))
                throw CompileFailure(GesDiagnosticCodes.CompileUnsupportedConstruct, "GameEventScript binary compiler did not lower the deferred store read of a let binding.");
        }

        // The statement's first evaluated expression is the name itself (a for source or the root of a selector chain),
        // and nothing else in it names it.
        private static bool IsSoleLeadingUse(GesStatementNode statement, string name)
        {
            switch (statement)
            {
                case GesForStatementNode { Source: GesCollectionIterationSourceNode { Expression: GesIdentifierExpressionNode source } } loop when source.Name == name:
                    return !MayMention(loop.Body.Statements, name);
                case GesLetStatementNode { Expression: GesCollectionAccessExpressionNode access }: return IsSoleChainRoot(access, name);
                case GesExpressionStatementNode { Expression: GesCollectionAccessExpressionNode access }: return IsSoleChainRoot(access, name);
                default: return false;
            }
        }

        private static bool IsSoleChainRoot(GesCollectionAccessExpressionNode access, string name)
        {
            GesExpressionNode current = access;
            while (current is GesCollectionAccessExpressionNode link)
            {
                if (MayMention(link.Selector, name)) return false;
                current = link.Target;
            }

            return current is GesIdentifierExpressionNode root && root.Name == name;
        }

        // Conservative: a node this walk does not know may name the binding.
        private static bool MayMention(IReadOnlyList<GesStatementNode> statements, string name)
        {
            foreach (var statement in statements)
            {
                if (MayMention(statement, name)) return true;
            }

            return false;
        }

        private static bool MayMention(GesStatementNode statement, string name)
        {
            switch (statement)
            {
                case GesLetStatementNode let: return MayMention(let.Expression, name);
                case GesExpressionStatementNode expression: return MayMention(expression.Expression, name);
                case GesPublishStatementNode publish: return MayMention(publish.MessageExpression, name) || MayMention(publish.TagExpressions, name);
                case GesIfStatementNode branch:
                    foreach (var condition in branch.Conditions)
                    {
                        if (MayMention(condition.Expression, name)) return true;
                    }

                    return MayMention(branch.ThenBody.Statements, name) || branch.ElseBody is { } otherwise && MayMention(otherwise.Statements, name);
                case GesForStatementNode loop: return MayMention(loop.Source, name) || MayMention(loop.Body.Statements, name);
                case GesSeededRandomStatementNode seeded: return MayMention(seeded.SeedExpression, name) || MayMention(seeded.Body.Statements, name);
                case GesReturnStatementNode returned: return MayMention(returned.Expression, name);
                case GesDecisionStatementNode: return false;
                case GesTransactionStatementNode transaction: return MayMention(transaction.Key, name) || MayMention(transaction.Statements, name);
                case GesVerbStatementNode verb: return MayMention(verb.Path, name) || MayMention(verb.Value, name);
                case GesRefusalStatementNode refusal:
                    if (MayMention(refusal.Entry, name)) return true;
                    foreach (var step in refusal.Place ?? [])
                        if (MayMention(step.Index, name)) return true;
                    return false;
                default: return true;
            }
        }

        private static bool MayMention(GesIterationSourceNode source, string name)
            => source switch
            {
                GesCollectionIterationSourceNode collection => MayMention(collection.Expression, name),
                GesRangeIterationSourceNode range => MayMention(range.RangeExpression, name),
                _ => true
            };

        private static bool MayMention(IReadOnlyList<GesExpressionNode> expressions, string name)
        {
            foreach (var expression in expressions)
            {
                if (MayMention(expression, name)) return true;
            }

            return false;
        }

        private static bool MayMention(GesArgumentListNode arguments, string name)
        {
            foreach (var argument in arguments.Arguments)
            {
                if (MayMention(argument.Expression, name)) return true;
            }

            return false;
        }

        private static bool MayMention(GesExpressionNode? expression, string name)
        {
            switch (expression)
            {
                case null: return false;
                case GesIdentifierExpressionNode identifier: return identifier.Name == name;
                case GesCallExpressionNode call: return call.Name == name || MayMention(call.ArgumentList, name);
                case GesBooleanLiteralExpressionNode or GesNothingLiteralExpressionNode or GesIntegerLiteralExpressionNode or GesFloatLiteralExpressionNode or
                    GesPercentageLiteralExpressionNode or GesUnitIntegerLiteralExpressionNode or GesUnitFloatLiteralExpressionNode or GesTextLiteralExpressionNode or
                    GesTagLiteralExpressionNode or GesConstantReferenceExpressionNode or GesHandlerLiteralExpressionNode or GesTypeValueExpressionNode or GesDiceExpressionNode or GesSeriesExpressionNode:
                    return false;
                case GesMessageLiteralExpressionNode message: return MayMention(message.ArgumentList, name);
                case GesExtensionCallExpressionNode extension: return MayMention(extension.ArgumentList, name);
                case GesTypeConstructorExpressionNode constructor: return MayMention(constructor.ArgumentList, name);
                case GesListLiteralExpressionNode list: return MayMention(list.Items, name);
                case GesMapLiteralExpressionNode map:
                    foreach (var entry in map.Entries)
                    {
                        if (MayMention(entry.Value, name)) return true;
                    }

                    return false;
                case GesUnaryExpressionNode unary: return MayMention(unary.Operand, name);
                case GesIntrinsicCallExpressionNode intrinsic: return MayMention(intrinsic.Arguments, name);
                case GesVariadicTaggedExpressionNode variadic: return MayMention(variadic.Arguments, name);
                case GesBetweenExpressionNode between: return MayMention(between.Value, name) || MayMention(between.Minimum, name) || MayMention(between.Maximum, name);
                case GesClampExpressionNode clamp: return MayMention(clamp.Value, name) || MayMention(clamp.Minimum, name) || MayMention(clamp.Maximum, name);
                case GesRangeExpressionNode range: return MayMention(range.FromExpression, name) || MayMention(range.ToExpression, name) || MayMention(range.StepExpression, name);
                case GesRandomExpressionNode random: return MayMention(random.FromExpression, name) || MayMention(random.ToExpression, name);
                case GesSeededRandomExpressionNode seeded: return MayMention(seeded.SeedExpression, name) || MayMention(seeded.BodyExpression, name);
                case GesGeneratedCollectionExpressionNode generated:
                    return MayMention(generated.Source, name) || MayMention(generated.Predicate, name) || MayMention(generated.Projection, name);
                case GesGuardedChoiceExpressionNode guarded:
                    foreach (var branch in guarded.Branches)
                    {
                        if (MayMention(branch.ValueExpression, name) || MayMention(branch.ConditionExpression, name)) return true;
                    }

                    return MayMention(guarded.OtherwiseExpression, name);
                case GesBinaryExpressionNode binary: return MayMention(binary.Left, name) || MayMention(binary.Right, name);
                case GesPredicateCallExpressionNode predicate: return predicate.PredicateName == name || MayMention(predicate.Value, name);
                case GesExtensionPredicateExpressionNode extensionPredicate: return MayMention(extensionPredicate.Value, name);
                case GesTypeCheckExpressionNode check: return MayMention(check.Value, name);
                case GesNothingCheckExpressionNode check: return MayMention(check.Value, name);
                case GesSignatureCheckExpressionNode check: return MayMention(check.Value, name);
                case GesTypeCastExpressionNode cast: return MayMention(cast.Value, name);
                case GesMemberAccessExpressionNode member: return MayMention(member.Target, name);
                case GesCombinedCollectionExpressionNode combined: return MayMention(combined.Sources, name);
                case GesStoreExpressionNode store: return MayMention(store.Root, name) || MayMention(store.Part, name);
                case GesStoreReadExpressionNode read: return MayMention(read.Root, name);
                case GesCollectionAccessExpressionNode access: return MayMention(access.Target, name) || MayMention(access.Selector, name);
                case GesSendExpressionNode send:
                    return MayMention(send.Message, name) || MayMention(send.Tags, name) || MayMention(send.Delay, name) || MayMention(send.Name, name) || MayMention(send.Watched, name);
                case GesCancelExpressionNode cancel: return MayMention(cancel.Name, name);
                case GesFailExpressionNode fail: return MayMention(fail.Tag, name) || MayMention(fail.Details, name);
                case GesSubscribeExpressionNode subscribe: return MayMention(subscribe.Target, name);
                default: return true;
            }
        }

        private static bool MayMention(GesCollectionSelectorNode selector, string name)
            => selector switch
            {
                GesSequenceSliceSelectorNode or GesDrawSelectorNode or GesShuffleSelectorNode or GesReverseSelectorNode or GesSortSelectorNode => false,
                GesForeachSelectorNode foreach_ => MayMention(foreach_.Expression, name),
                GesExpressionSelectorNode expression => MayMention(expression.Expression, name),
                GesSeriesTermSelectorNode term => MayMention(term.IndexExpression, name),
                GesPredicateSelectorNode predicate => MayMention(predicate.Predicate, name),
                GesCountSelectorNode count => MayMention(count.Predicate, name),
                GesChooseSelectorNode choose => MayMention(choose.Predicate, name) || MayMention(choose.WeightExpression, name),
                GesEdgeSelectorNode edge => MayMention(edge.Predicate, name),
                GesFilterSelectorNode filter => MayMention(filter.Predicate, name),
                GesSumSelectorNode sum => MayMention(sum.Projection, name),
                GesAverageSelectorNode average => MayMention(average.Projection, name),
                GesFoldSelectorNode fold => MayMention(fold.Seed, name) || MayMention(fold.Projection, name),
                GesSelectSelectorNode select => MayMention(select.Projection, name),
                GesMapSelectorNode map => MayMention(map.KeyProjection, name) || MayMention(map.ValueProjection, name),
                GesMinSelectorNode min => MayMention(min.Projection, name),
                GesMaxSelectorNode max => MayMention(max.Projection, name),
                GesArgExtremaSelectorNode extrema => MayMention(extrema.Projection, name) || MayMention(extrema.Keys, name),
                GesContainsSelectorNode contains => MayMention(contains.ValueExpression, name),
                GesDistinctSelectorNode distinct => MayMention(distinct.Projection, name),
                GesGroupBySelectorNode group => MayMention(group.Projection, name),
                GesOrderBySelectorNode order => MayMention(order.Projection, name),
                _ => true
            };
    }
}
