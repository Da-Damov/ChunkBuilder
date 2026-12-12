using System.Globalization;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Built-in functions of cubic script (spec.md §7). Every name has a Russian and an
/// English alias registered in the shared builtins environment; unknown names stay
/// ordinary identifiers so user functions may shadow them.
/// </summary>
public static class Builtins
{
    public static void Register(ScriptEnvironment environment, Interpreter interpreter)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(interpreter);

        Add(environment, "диапазон", "range",
            (_, args, _) =>
            {
                RequireCount(args, 2, "диапазон");
                return new CubicRange(RequireInteger(args[0], "диапазон"), RequireInteger(args[1], "диапазон"));
            });

        Add(environment, "длина", "len",
            (_, args, _) =>
            {
                RequireCount(args, 1, "длина");
                return args[0] switch
                {
                    string text => (long)text.Length,
                    List<object?> list => (long)list.Count,
                    CubicDict dict => (long)dict.Count,
                    _ => throw TypeError("длина", "строка, список или словарь", args[0])
                };
            });

        Add(environment, "строка", "str",
            (_, args, _) =>
            {
                RequireCount(args, 1, "строка");
                return CubicValue.Display(args[0]);
            });

        Add(environment, "число", "number",
            (_, args, _) =>
            {
                RequireCount(args, 1, "число");
                switch (args[0])
                {
                    case long or double:
                        return args[0];
                    case string text:
                    {
                        string trimmed = text.Trim();
                        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
                            return integer;
                        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
                            return real;
                        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
                            "число: строку «" + text + "» нельзя превратить в число.");
                    }
                    default:
                        throw TypeError("число", "строка или число", args[0]);
                }
            });

        Add(environment, "минимум", "min",
            (_, args, _) =>
            {
                RequireCount(args, 2, "минимум");
                return MinMax(args[0], args[1], true);
            });

        Add(environment, "максимум", "max",
            (_, args, _) =>
            {
                RequireCount(args, 2, "максимум");
                return MinMax(args[0], args[1], false);
            });

        Add(environment, "модуль", "abs",
            (_, args, _) =>
            {
                RequireCount(args, 1, "модуль");
                if (args[0] is long integer)
                {
                    if (integer == long.MinValue)
                        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                            SourceSpan.At(1, 1), "модуль: переполнение.");
                    return Math.Abs(integer);
                }

                if (args[0] is double real)
                    return Math.Abs(real);
                throw TypeError("модуль", "число", args[0]);
            });

        Add(environment, "округлить", "round",
            (_, args, _) =>
            {
                RequireCount(args, 1, "округлить");
                double value = args[0] switch
                {
                    long integer => integer,
                    double real => real,
                    _ => throw TypeError("округлить", "число", args[0])
                };
                double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
                if (rounded < long.MinValue || rounded > long.MaxValue)
                    throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
                        "округлить: результат не помещается в целое.");
                return (long)rounded;
            });

        Add(environment, "содержит", "contains",
            (_, args, _) =>
            {
                RequireCount(args, 2, "содержит");
                return args[0] switch
                {
                    string text => args[1] is string part
                        ? text.Contains(part, StringComparison.Ordinal)
                        : throw TypeError("содержит", "строка", args[1]),
                    List<object?> list => list.Any(item => CubicValue.EqualsValue(item, args[1])),
                    CubicDict dict => args[1] is string key
                        ? dict.ContainsKey(key)
                        : throw TypeError("содержит", "строка-ключ", args[1]),
                    _ => throw TypeError("содержит", "строка, список или словарь", args[0])
                };
            });

        Add(environment, "ключи", "keys",
            (_, args, _) =>
            {
                RequireCount(args, 1, "ключи");
                return args[0] is CubicDict dict
                    ? dict.KeyList()
                    : throw TypeError("ключи", "словарь", args[0]);
            });

        Add(environment, "значения", "values",
            (_, args, _) =>
            {
                RequireCount(args, 1, "значения");
                return args[0] is CubicDict dict
                    ? dict.ValueList()
                    : throw TypeError("значения", "словарь", args[0]);
            });

        Add(environment, "вывести", "print",
            (interpreter, args, _) =>
            {
                interpreter.Context.Print(string.Join(" ", args.Select(CubicValue.Display)));
                return null;
            });

        Add(environment, "случайно", "random",
            (interpreter, args, _) =>
            {
                RequireCount(args, 2, "случайно");
                return interpreter.Context.NextRandom(
                    RequireInteger(args[0], "случайно"), RequireInteger(args[1], "случайно"));
            });

        Add(environment, "шум", "noise",
            (interpreter, args, _) =>
            {
                RequireCount(args, 1, "шум");
                return interpreter.Context.Noise(1, RequireNumber(args[0], "шум"), 0, 0);
            });

        Add(environment, "шум2", "noise2",
            (interpreter, args, _) =>
            {
                RequireCount(args, 2, "шум2");
                return interpreter.Context.Noise(2,
                    RequireNumber(args[0], "шум2"), RequireNumber(args[1], "шум2"), 0);
            });

        Add(environment, "шум3", "noise3",
            (interpreter, args, _) =>
            {
                RequireCount(args, 3, "шум3");
                return interpreter.Context.Noise(3,
                    RequireNumber(args[0], "шум3"), RequireNumber(args[1], "шум3"),
                    RequireNumber(args[2], "шум3"));
            });

        Add(environment, "хеш", "hash",
            (interpreter, args, _) =>
            {
                RequireCount(args, 3, "хеш");
                return interpreter.Context.Hash(
                    RequireInteger(args[0], "хеш"), RequireInteger(args[1], "хеш"),
                    RequireInteger(args[2], "хеш"));
            });

        Add(environment, "постройка", "build",
            (interpreter, args, _) =>
            {
                RequireCount(args, 1, "постройка");
                return interpreter.Context.CreateBuild(
                    args[0] as string ?? throw TypeError("постройка", "строка", args[0]));
            });
    }

    static void Add(ScriptEnvironment environment, string russian, string english,
        Func<Interpreter, IReadOnlyList<object?>, IReadOnlyDictionary<string, object?>?, object?> invoke)
    {
        environment.Define(russian, new BuiltinFunctionValue(russian, invoke));
        environment.Define(english, new BuiltinFunctionValue(english, invoke));
    }

    static void RequireCount(IReadOnlyList<object?> args, int count, string name)
    {
        if (args.Count != count)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.ArgumentError, "", SourceSpan.At(1, 1),
                name + ": ожидалось аргументов " + count + ", передано " + args.Count + ".");
    }

    static long RequireInteger(object? value, string name)
    {
        if (value is long integer)
            return integer;
        throw TypeError(name, "целое число", value);
    }

    static double RequireNumber(object? value, string name)
    {
        if (value is long integer)
            return integer;
        if (value is double real)
            return real;
        throw TypeError(name, "число", value);
    }

    static object MinMax(object? a, object? b, bool min)
    {
        if (!CubicValue.IsNumber(a) || !CubicValue.IsNumber(b))
        {
            if (!CubicValue.IsNumber(a))
                throw TypeError(min ? "минимум" : "максимум", "число", a);
            throw TypeError(min ? "минимум" : "максимум", "число", b);
        }

        if (a is long x && b is long y)
            return min ? Math.Min(x, y) : Math.Max(x, y);
        double dx = CubicValue.ToDouble(a, min ? "минимум" : "максимум");
        double dy = CubicValue.ToDouble(b, min ? "минимум" : "максимум");
        return min ? Math.Min(dx, dy) : Math.Max(dx, dy);
    }

    static ScriptRuntimeException TypeError(string name, string expected, object? actual) =>
        new(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
            name + ": ожидалось " + expected + ", получено " + CubicValue.TypeName(actual) + ".");
}
