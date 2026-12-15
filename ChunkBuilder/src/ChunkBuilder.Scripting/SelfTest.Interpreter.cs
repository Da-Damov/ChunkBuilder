namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    sealed class RecordingContext : InterpreterContext
    {
        public List<string> Printed { get; } = new();

        public override void Print(string text) => Printed.Add(text);
    }

    static string CheckInterpreter()
    {
        const string source =
            "класс животное:\n" +
            "    параметр имя = \"?\"\n" +
            "    функция сказать(себя):\n" +
            "        вернуть себя.имя\n" +
            "класс собака(животное):\n" +
            "    функция сказать(себя):\n" +
            "        вернуть \"гав \" + себя.имя\n" +
            "функция сумма(до):\n" +
            "    параметр итог = 0\n" +
            "    для i в 0..до:\n" +
            "        итог = итог + i\n" +
            "    вернуть итог\n" +
            "функция тест():\n" +
            "    параметр l = [1, 2]\n" +
            "    l[0] = 5\n" +
            "    параметр d = { a: 1 }\n" +
            "    d[\"b\"] = 2\n" +
            "    параметр a = животное(имя=\"кот\")\n" +
            "    параметр b = собака(\"пёс\")\n" +
            "    вывести(\"ok\")\n" +
            "    вернуть [сумма(4), l[0], d[\"b\"], a.сказать(), b.сказать(), 7 / 2, 7 % 4]\n";

        var context = new RecordingContext();
        string error = MakeInterpreter(source, context, out Interpreter? interpreter);
        if (error != "ok")
            return "cubic interpreter: " + error;

        object? result = interpreter!.CallByName("selftest", "тест");
        if (result is not List<object?> list
            || !Equals(list[0], 10L)
            || !Equals(list[1], 5L)
            || !Equals(list[2], 2L)
            || !Equals(list[3], "кот")
            || !Equals(list[4], "гав пёс")
            || !Equals(list[5], 3.5)
            || !Equals(list[6], 3L))
            return "cubic interpreter: результат выражений";
        if (context.Printed.Count != 1 || context.Printed[0] != "ok")
            return "cubic interpreter: вывод";

        const string errors =
            "функция деление():\n    вернуть 1 / 0\n" +
            "функция тип():\n    вернуть 1 + \"a\"\n" +
            "функция рекурсия(n):\n    вернуть рекурсия(n + 1)\n";
        error = MakeInterpreter(errors, new RecordingContext(), out Interpreter? errorInterpreter);
        if (error != "ok")
            return "cubic interpreter: " + error;
        if (RuntimeCode(errorInterpreter!, "деление") != ScriptDiagnosticCodes.DivisionByZero)
            return "cubic interpreter: деление на ноль";
        if (RuntimeCode(errorInterpreter!, "тип") != ScriptDiagnosticCodes.TypeError)
            return "cubic interpreter: ошибка типа";
        if (RuntimeCode(errorInterpreter!, "рекурсия", 0L) != ScriptDiagnosticCodes.RecursionLimit)
            return "cubic interpreter: защита от переполнения стека";

        return "ok";
    }

    static string MakeInterpreter(string source, InterpreterContext context, out Interpreter? interpreter)
    {
        interpreter = null;
        ParseResult parsed = ScriptParser.ParseScript("selftest.cubic", source);
        if (!parsed.Ok || parsed.Module == null)
            return FirstError(parsed.Diagnostics);

        var unit = new ScriptUnit
        {
            Modules = new Dictionary<string, Module>(StringComparer.Ordinal)
            {
                ["selftest"] = parsed.Module
            }
        };
        interpreter = new Interpreter(unit, context);
        return "ok";
    }

    static string RuntimeCode(Interpreter interpreter, string function, params object?[] arguments)
    {
        try
        {
            interpreter.CallByName("selftest", function, arguments);
            return "ok";
        }
        catch (ScriptRuntimeException exception)
        {
            return exception.Code;
        }
    }
}
