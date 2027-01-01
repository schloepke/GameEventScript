// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime;

namespace GameEventScript.Syntax;

// The numeric values of tokens.
internal static class GesTokenValues
{
    extension(GesToken token)
    {
        public double FloatValue => token.NumericValue.Number;

        private GesConstant NumericValue => GesConstantFolding.Number(GesNumberLiteral.Read(token.Text, 0, token.Text.Length, percentage: token.Kind == GesTokenKind.Percentage,
            allowGrouping: false, percentageMagnitude: token.Kind == GesTokenKind.Percentage));

        // The unit type name of a UnitNumber, from the unit spelling that ends it, as the lexer matched it.
        public string UnitName => GesQuantityUnits.TryMatchTrailingSuffix(token.Text, 0, token.Text.Length, out var suffix) ? suffix.Unit.ToTypeName() : string.Empty;

        public long? GetIntegerValue()
        {
            var value = token.NumericValue;
            return value.Kind == GesConstantKind.Integer ? value.Integer : null;
        }
    }
}
