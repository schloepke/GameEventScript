// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

internal static partial class GesCompiler
{
    private sealed partial class BinaryCompiler
    {
        private static string? AssemblySpecialSignature(GesAssemblyLine line) => line.Name switch
        {
            "Add" or "Subtract" or "Multiply" or "Divide" or "Power" or "IntegerDivide" or "Modulo" or "Remainder" or "Min" or "Max" when line.Operands.Count == 4 => "wrrt",
            "Move" or "Negate" or "Abs" when line.Operands.Count == 3 => "wrt",
            "ParseLiteral" when line.Operands.Count == 3 => "wrt",
            "Clamp" when line.Operands.Count == 5 => "wrrrt",
            "LoadInteger" when line.Operands.Count == 3 => "wiq",
            "LoadFloat" when line.Operands.Count == 3 => "wfq",
            "Cast" or "CheckType" => "wry",
            "CastUnit" or "CheckUnit" => "wrq",
            "CheckSignature" => "wre",
            "CreateSeries" => "wz",
            "RandomPush" => "r",
            "RandomPushConstant" => "i",
            "RandomPop" => "",
            "HasPattern" or "TakePattern" => line.Operands.Count == 5 ? "wrpsr" : "wrps",
            "SplitText" => line.Operands.Count == 2 ? "wr" : "wrr",
            "CancelTimers" when line.Operands.Count == 2 => line.Operands[1] is GesIdentifierExpressionNode ? "wr" : "wt",
            "Failure" => line.Operands.Count == 3 ? line.Operands[1] is GesIdentifierExpressionNode ? "wrr" : "wtr" : "wr",
            "Subscribe" or "Unsubscribe" => line.Operands.Count switch { 2 => "wr", 3 => "wtr", _ => "wtrr" },
            _ => null
        };

        private GesBytecodeTypeKind AssemblyType(GesExpressionNode operand)
        {
            var name = AssemblyText(operand);
            return name == "Number" ? GesBytecodeTypeKind.Float : GetBytecodeTypeKind(GameEventScript.Syntax.GesLiteralForms.FormName(name)) ?? throw AssemblyFailure("Unknown assembly type.", name, operand);
        }

        // Unit tags are the portable unit type names, plus the short tags #m and #s.
        private GesQuantityUnit AssemblyUnit(GesExpressionNode operand)
            => AssemblyText(operand) switch
            {
                "none" => GesQuantityUnit.UnitNone,
                "m" => GesQuantityUnit.UnitMeter,
                "s" => GesQuantityUnit.UnitSecond,
                var name when name != "\u00B0" && GesQuantityUnits.ParseTypeName(name) is { } unit => unit,
                var name => throw AssemblyFailure("Unknown assembly unit.", name, operand)
            };

        private GesBytecodeSeriesKind AssemblySeries(GesExpressionNode operand)
            => AssemblyText(operand) switch
            {
                "fibonacci" => GesBytecodeSeriesKind.Fibonacci,
                "factorial" => GesBytecodeSeriesKind.Factorial,
                var name => throw AssemblyFailure("Unknown assembly series.", name, operand)
            };

        private GesBytecodePatternKind AssemblyPattern(GesExpressionNode operand)
            => AssemblyText(operand) switch
            {
                "countAny" => GesBytecodePatternKind.CountAny,
                "countFace" => GesBytecodePatternKind.CountFace,
                "fullHouse" => GesBytecodePatternKind.FullHouse,
                "straight" => GesBytecodePatternKind.Straight,
                var name => throw AssemblyFailure("Unknown assembly pattern.", name, operand)
            };

        private bool EmitAssemblySpecial(GesAssemblyLine line, GesRegisterRef[] registers)
        {
            var args = line.Operands;
            switch (line.Name)
            {
                case "Add" or "Subtract" or "Multiply" or "Divide" or "Power" or "IntegerDivide" or "Modulo" or "Remainder" or "Min" or "Max" when args.Count == 4:
                    if (AssemblyText(args[3]) != "numeric") throw AssemblyFailure("Unknown arithmetic mode.");
                    _builder.NumericBinary(Enum.Parse<GesBytecodeOpCode>(line.Name), registers[0], registers[1], registers[2]);
                    break;
                case "Move" or "Negate" or "Abs" when args.Count == 3:
                    if (AssemblyText(args[2]) != "numeric") throw AssemblyFailure("Unknown arithmetic mode.");
                    _builder.NumericUnary(Enum.Parse<GesBytecodeOpCode>(line.Name), registers[0], registers[1]);
                    break;
                case "ParseLiteral" when args.Count == 3:
                    if (AssemblyText(args[2]) != "strict") throw AssemblyFailure("Unknown parse mode.");
                    _builder.ParseLiteral(registers[0], registers[1], strict: true);
                    break;
                case "Clamp" when args.Count == 5:
                    if (AssemblyText(args[4]) != "numeric") throw AssemblyFailure("Unknown arithmetic mode.");
                    _builder.NumericClamp(registers[0], registers[1], registers[2], registers[3]);
                    break;
                case "LoadInteger" when args.Count == 3: _builder.LoadInteger(registers[0], AssemblyInteger(args[1], long.MinValue, long.MaxValue), AssemblyUnit(args[2])); break;
                case "LoadFloat" when args.Count == 3: _builder.LoadFloat(registers[0], AssemblyNumber(args[1]), AssemblyUnit(args[2])); break;
                case "Cast": _builder.Cast(registers[0], registers[1], AssemblyType(args[2])); break;
                case "CheckType": _builder.CheckType(registers[0], registers[1], AssemblyType(args[2])); break;
                case "CheckSignature":
                    if (args[2] is not GesHandlerLiteralExpressionNode signature) throw AssemblyFailure("CheckSignature needs a handler signature such as Example(value).", line.Name);
                    _builder.CheckSignature(registers[0], registers[1], MessageShape(signature.Message, signature.SignatureLabels));
                    break;
                case "CastUnit": _builder.CastUnit(registers[0], registers[1], AssemblyUnit(args[2])); break;
                case "CheckUnit": _builder.CheckUnit(registers[0], registers[1], AssemblyUnit(args[2])); break;
                case "CreateSeries": _builder.CreateSeries(registers[0], AssemblySeries(args[1])); break;
                case "RandomPush": _builder.RandomPush(registers[0]); break;
                case "RandomPushConstant": _builder.RandomPushConstant(AssemblyInteger(args[0], long.MinValue, long.MaxValue)); break;
                case "RandomPop": _builder.RandomPop(); break;
                case "HasPattern":
                case "TakePattern":
                    var pattern = AssemblyPattern(args[2]);
                    var count = (short)AssemblyInteger(args[3], 0, short.MaxValue);
                    if ((pattern == GesBytecodePatternKind.CountFace) != (args.Count == 5)) throw AssemblyFailure("Only countFace takes a face operand.");
                    if (line.Name == "HasPattern") _builder.HasPattern(registers[0], registers[1], pattern, count, args.Count == 5 ? registers[4] : null);
                    else _builder.TakePattern(registers[0], registers[1], pattern, count, args.Count == 5 ? registers[4] : null);
                    break;
                case "SplitText":
                    _builder.AddOpcode(GesBytecodeOpCode.SplitText, dst: GesOperand.Register(registers[0]), x: GesOperand.Register(registers[1]),
                        y: args.Count == 3 ? GesOperand.Register(registers[2]) : default, a: GesOperand.U16((ushort)(args.Count == 2 ? 1 : 0)));
                    break;
                case "CancelTimers":
                    var mode = args[1] is GesIdentifierExpressionNode ? (ushort)0 : AssemblyText(args[1]) switch
                    {
                        "named" => (ushort)1,
                        "all" => (ushort)2,
                        var name => throw AssemblyFailure("Unknown timer cancel mode.", name, args[1])
                    };
                    _builder.AddOpcode(GesBytecodeOpCode.CancelTimers, dst: GesOperand.Register(registers[0]),
                        x: mode == 0 ? GesOperand.Register(registers[1]) : default, a: GesOperand.U16(mode));
                    break;
                case "Failure":
                    if (args.Count == 2 || args[1] is GesIdentifierExpressionNode) _builder.CreateFailure(registers[0], registers[1], args.Count == 3 ? registers[2] : null);
                    else
                        _builder.ReadFailure(registers[0], registers[2], AssemblyText(args[1]) switch
                        {
                            "test" => GesFailureMode.Test,
                            "tag" => GesFailureMode.Tag,
                            "details" => GesFailureMode.Details,
                            var name => throw AssemblyFailure("Unknown failure mode.", name, args[1])
                        });
                    break;
                case "Subscribe" or "Unsubscribe":
                    var subscription = args.Count == 2 ? (ushort)0 : AssemblyText(args[1]) switch
                    {
                        "store" when args.Count == 3 => (ushort)1,
                        "root" when args.Count == 4 => (ushort)2,
                        var name => throw AssemblyFailure("Unknown subscription mode.", name, args[1])
                    };
                    _builder.AddOpcode(Enum.Parse<GesBytecodeOpCode>(line.Name), dst: GesOperand.Register(registers[0]), x: GesOperand.Register(registers[subscription == 0 ? 1 : 2]),
                        y: subscription == 2 ? GesOperand.Register(registers[3]) : default, a: GesOperand.U16(subscription));
                    break;
                default: return false;
            }
            return true;
        }
    }
}
