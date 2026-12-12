using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class InterpreterTests
{
    sealed class TestContext : InterpreterContext
    {
        public List<string> Printed { get; } = new();

        public override void Print(string text) => Printed.Add(text);
    }

    const string ModulePath = "тест";

    static Interpreter Create(string source, TestContext? context = null)
    {
        ParseResult parsed = ScriptParser.ParseScript(ModulePath + ".cubic", source);
        Assert.True(parsed.Ok, string.Join("\n", parsed.Diagnostics));
        var unit = new ScriptUnit
        {
            Modules = new Dictionary<string, Module>(StringComparer.Ordinal) { [ModulePath] = parsed.Module! }
        };
        return new Interpreter(unit, context ?? new TestContext());
    }

    static object? Call(Interpreter interpreter, string name, params object?[] args)
        => interpreter.CallByName(ModulePath, name, args);

    static object? CallNamed(Interpreter interpreter, string name,
        IReadOnlyList<object?> args, IReadOnlyDictionary<string, object?> named)
    {
        FunctionValue function = interpreter.FindFunction(ModulePath, name)
            ?? throw new InvalidOperationException("нет функции " + name);
        return interpreter.CallFunction(function, args, named);
    }

    static object? Run(string body)
    {
        Interpreter interpreter = Create("функция тест():\n" + body);
        return Call(interpreter, "тест");
    }

    static ScriptRuntimeException RunError(string body)
    {
        Interpreter interpreter = Create("функция тест():\n" + body);
        return Assert.Throws<ScriptRuntimeException>(() => Call(interpreter, "тест"));
    }

    // ------------------------------------------------------------ numbers and strings

    [Fact]
    public void Arithmetic_FollowsPrecedence()
    {
        Assert.Equal(7L, Run("    вернуть 1 + 2 * 3\n"));
        Assert.Equal(3.5, Run("    вернуть 7 / 2\n"));
        Assert.Equal(3L, Run("    вернуть 7 % 4\n"));
        Assert.Equal(1L, Run("    вернуть -(2 - 3)\n"));
    }

    [Fact]
    public void IntegerStaysInteger_UnlessDivided()
    {
        Assert.IsType<long>(Run("    вернуть 2 + 2\n"));
        Assert.IsType<double>(Run("    вернуть 4 / 2\n"));
        Assert.IsType<double>(Run("    вернуть 2.0 + 1\n"));
    }

    [Fact]
    public void Strings_ConcatenateAndCompare()
    {
        Assert.Equal("ab", Run("    вернуть \"a\" + \"b\"\n"));
        Assert.Equal(true, Run("    вернуть \"a\" < \"b\"\n"));
    }

    [Fact]
    public void Logic_ShortCircuitsAndRequiresBooleans()
    {
        Assert.Equal(false, Run("    вернуть ложь и (1 / 0 == 0)\n"));
        Assert.Equal(true, Run("    вернуть истина или (1 / 0 == 0)\n"));
        Assert.Equal(ScriptDiagnosticCodes.TypeError, RunError("    вернуть 1 и истина\n").Code);
    }

    // ------------------------------------------------------------ control flow

    [Fact]
    public void For_IteratesInclusiveRange()
    {
        Assert.Equal(10L, Run(
            "    параметр итог = 0\n" +
            "    для i в 0..4:\n" +
            "        итог = итог + i\n" +
            "    вернуть итог\n"));
    }

    [Fact]
    public void For_IteratesListsStringsAndDictKeys()
    {
        Assert.Equal("abc", Run(
            "    параметр s = \"\"\n" +
            "    для c в \"abc\":\n" +
            "        s = s + c\n" +
            "    вернуть s\n"));
        Assert.Equal("abc", Run(
            "    параметр s = \"\"\n" +
            "    для c в { a: 1, b: 2, c: 3 }:\n" +
            "        s = s + c\n" +
            "    вернуть s\n"));
    }

    [Fact]
    public void While_And_IfElse()
    {
        Assert.Equal(3L, Run(
            "    параметр i = 0\n" +
            "    пока i < 3:\n" +
            "        i = i + 1\n" +
            "    если i == 3:\n" +
            "        вернуть i\n" +
            "    иначе:\n" +
            "        вернуть -1\n"));
    }

    [Fact]
    public void Return_LeavesNestedLoops()
    {
        Assert.Equal(2L, Run(
            "    для i в 0..5:\n" +
            "        для j в 0..5:\n" +
            "            если i == 2 и j == 1:\n" +
            "                вернуть i\n" +
            "    вернуть -1\n"));
    }

    // ------------------------------------------------------------ functions

    [Fact]
    public void Functions_UseParameterDefaultsAndNamedArguments()
    {
        Interpreter interpreter = Create(
            "функция f(a, b):\n" +
            "    параметр b = 10\n" +
            "    вернуть a + b\n");
        Assert.Equal(11L, Call(interpreter, "f", 1L));
        Assert.Equal(3L, CallNamed(interpreter, "f", new object?[] { 1L },
            new Dictionary<string, object?> { ["b"] = 2L }));
    }

    [Fact]
    public void Recursion_WorksAndIsBounded()
    {
        Interpreter interpreter = Create(
            "функция факт(n):\n" +
            "    если n <= 1:\n" +
            "        вернуть 1\n" +
            "    вернуть n * факт(n - 1)\n");
        Assert.Equal(120L, Call(interpreter, "факт", 5L));

        Interpreter runaway = Create(
            "функция r(n):\n" +
            "    вернуть r(n + 1)\n");
        ScriptRuntimeException error = Assert.Throws<ScriptRuntimeException>(() => Call(runaway, "r", 0L));
        Assert.Equal(ScriptDiagnosticCodes.RecursionLimit, error.Code);
    }

    [Fact]
    public void UnknownNamedArgument_IsAnError()
    {
        Interpreter interpreter = Create("функция f(a):\n    вернуть a\n");
        ScriptRuntimeException error = Assert.Throws<ScriptRuntimeException>(
            () => CallNamed(interpreter, "f", Array.Empty<object?>(),
                new Dictionary<string, object?> { ["b"] = 1L }));
        Assert.Equal(ScriptDiagnosticCodes.ArgumentError, error.Code);
    }

    // ------------------------------------------------------------ collections

    [Fact]
    public void ListsAndDicts_AreMutableAndIndexed()
    {
        object? result = Run(
            "    параметр l = [1, 2]\n" +
            "    l[0] = 5\n" +
            "    параметр d = { a: 1 }\n" +
            "    d[\"b\"] = 2\n" +
            "    вернуть [l[0], d[\"a\"], d[\"b\"], длина(d)]\n");
        var list = Assert.IsType<List<object?>>(result);
        Assert.Equal(new object?[] { 5L, 1L, 2L, 2L }, list);
    }

    [Fact]
    public void Equality_IsStructuralForCollections()
    {
        Assert.Equal(true, Run("    вернуть [1, 2] == [1, 2]\n"));
        Assert.Equal(false, Run("    вернуть [1, 2] == [2, 1]\n"));
        Assert.Equal(true, Run("    вернуть { a: 1, b: 2 } == { b: 2, a: 1 }\n"));
        Assert.Equal(true, Run("    вернуть 1 == 1.0\n"));
    }

    [Fact]
    public void Dict_KeepsInsertionOrder()
    {
        object? result = Run(
            "    параметр d = { b: 1, a: 2 }\n" +
            "    d[\"c\"] = 3\n" +
            "    вернуть ключи(d)\n");
        Assert.Equal(new List<object?> { "b", "a", "c" }, Assert.IsType<List<object?>>(result));
    }

    // ------------------------------------------------------------ classes

    [Fact]
    public void Classes_InheritFieldsAndMethods()
    {
        Interpreter interpreter = Create(
            "класс животное:\n" +
            "    параметр имя = \"?\"\n" +
            "    функция сказать(себя):\n" +
            "        вернуть себя.имя\n" +
            "класс собака(животное):\n" +
            "    функция сказать(себя):\n" +
            "        вернуть \"гав \" + себя.имя\n" +
            "функция тест():\n" +
            "    параметр a = животное(имя=\"кот\")\n" +
            "    параметр b = собака(\"пёс\")\n" +
            "    вернуть [a.сказать(), b.сказать()]\n");
        Assert.Equal(new List<object?> { "кот", "гав пёс" },
            Assert.IsType<List<object?>>(Call(interpreter, "тест")));
    }

    [Fact]
    public void Classes_BaseFieldsAreInherited()
    {
        Interpreter interpreter = Create(
            "класс животное:\n" +
            "    параметр имя = \"?\"\n" +
            "класс собака(животное):\n" +
            "    параметр возраст = 1\n" +
            "функция тест():\n" +
            "    параметр b = собака(\"пёс\", 3)\n" +
            "    вернуть [b.имя, b.возраст]\n");
        Assert.Equal(new List<object?> { "пёс", 3L },
            Assert.IsType<List<object?>>(Call(interpreter, "тест")));
    }

    // ------------------------------------------------------------ builtins

    [Fact]
    public void Builtins_RussianAndEnglishAliases()
    {
        Assert.Equal(3L, Run("    вернуть длина(\"abc\")\n"));
        Assert.Equal(3L, Run("    вернуть len([1, 2, 3])\n"));
        Assert.Equal("1.5", Run("    вернуть строка(1.5)\n"));
        Assert.Equal(42L, Run("    вернуть число(\"42\")\n"));
        Assert.Equal(1.5, Run("    вернуть число(\"1.5\")\n"));
        Assert.Equal(2L, Run("    вернуть минимум(2, 3)\n"));
        Assert.Equal(3L, Run("    вернуть max(2, 3)\n"));
        Assert.Equal(3L, Run("    вернуть модуль(-3)\n"));
        Assert.Equal(3L, Run("    вернуть round(2.5)\n"));
        Assert.Equal(true, Run("    вернуть содержит(\"abc\", \"b\")\n"));
        Assert.Equal(true, Run("    вернуть contains({ a: 1 }, \"a\")\n"));
        Assert.Equal(new List<object?> { 1L },
            Assert.IsType<List<object?>>(Run("    вернуть значения({ a: 1 })\n")));
        Assert.Equal(new CubicRange(1, 3), Run("    вернуть диапазон(1, 3)\n"));
    }

    [Fact]
    public void Print_WritesThroughTheContext()
    {
        var context = new TestContext();
        Interpreter interpreter = Create(
            "функция тест():\n" +
            "    вывести(\"a\", 1, истина)\n" +
            "    print(\"b\")\n",
            context);
        Call(interpreter, "тест");
        Assert.Equal(new[] { "a 1 истина", "b" }, context.Printed);
    }

    // ------------------------------------------------------------ errors

    [Fact]
    public void RuntimeErrors_HaveCodesAndPositions()
    {
        ScriptRuntimeException type = RunError("    вернуть 1 + \"a\"\n");
        Assert.Equal(ScriptDiagnosticCodes.TypeError, type.Code);
        Assert.Equal(2, type.Span.Line);

        Assert.Equal(ScriptDiagnosticCodes.DivisionByZero, RunError("    вернуть 1 / 0\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.DivisionByZero, RunError("    вернуть 1 % 0\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.UndefinedName, RunError("    вернуть нет_такого\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.IndexOutOfRange, RunError("    вернуть [1][5]\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.NotCallable, RunError("    вернуть 1()\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.InvalidIteration, RunError("    для x в 1:\n        вернуть x\n").Code);
        Assert.Equal(ScriptDiagnosticCodes.UndefinedMember, RunError("    вернуть 1.нет\n").Code);
    }

    // ------------------------------------------------------------ ru/en

    [Fact]
    public void RussianAndEnglishFunctions_GiveTheSameResult()
    {
        Interpreter ru = Create(
            "функция сумма(до):\n" +
            "    параметр итог = 0\n" +
            "    для i в 0..до:\n" +
            "        если i % 2 == 0:\n" +
            "            итог = итог + i\n" +
            "    вернуть итог\n");
        Interpreter en = Create(
            "function сумма(до):\n" +
            "    parameter итог = 0\n" +
            "    for i in 0..до:\n" +
            "        if i % 2 == 0:\n" +
            "            итог = итог + i\n" +
            "    return итог\n");
        Assert.Equal(Call(ru, "сумма", 10L), Call(en, "сумма", 10L));
        Assert.Equal(30L, Call(ru, "сумма", 10L));
    }
}
