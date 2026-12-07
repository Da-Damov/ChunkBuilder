using System.Globalization;
using System.Text;

namespace ChunkBuilder.Scripting;

/// <summary>Runtime error with a source position; the runner turns it into a diagnostic.</summary>
public sealed class ScriptRuntimeException : Exception
{
    public ScriptRuntimeException(string code, string module, SourceSpan span, string message)
        : base(message)
    {
        Code = code;
        Module = module ?? "";
        Span = span;
    }

    public string Code { get; }
    public string Module { get; }
    public SourceSpan Span { get; }

    public ScriptDiagnostic ToDiagnostic() => new(
        Module.Length == 0 ? "" : Module + ".cubic",
        Math.Max(1, Span.Line),
        Math.Max(1, Span.Column),
        Code,
        ScriptSeverity.Error,
        Message);
}

/// <summary>An object of the host (chunk, build, ...) with property/method access from scripts.</summary>
public interface ICubicObject
{
    string TypeName { get; }

    bool TryGetMember(string name, out object? value);

    bool TrySetMember(string name, object? value, out string? error);
}

/// <summary>Inclusive integer range a..b (spec.md §4).</summary>
public sealed record CubicRange(long From, long To)
{
    public long Count => To < From ? 0 : To - From + 1;
}

/// <summary>
/// Ordered string-keyed map. Insertion order is part of the language (deterministic
/// iteration), unlike the platform dictionary order the architecture forbids.
/// </summary>
public sealed class CubicDict : IEnumerable<KeyValuePair<string, object?>>
{
    readonly List<string> order = new();
    readonly Dictionary<string, object?> map = new(StringComparer.Ordinal);

    public int Count => order.Count;

    public IReadOnlyList<string> Keys => order;

    public IEnumerable<object?> Values => order.Select(key => map[key]);

    public object? this[string key]
    {
        get => map[key];
        set => Set(key, value);
    }

    public void Set(string key, object? value)
    {
        if (!map.ContainsKey(key))
            order.Add(key);
        map[key] = value;
    }

    public bool TryGet(string key, out object? value) => map.TryGetValue(key, out value);

    public bool ContainsKey(string key) => map.ContainsKey(key);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        foreach (string key in order)
            yield return new KeyValuePair<string, object?>(key, map[key]);
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public List<object?> KeyList() => new(order);

    public List<object?> ValueList() => order.Select(key => map[key]).ToList();
}

/// <summary>A user function closed over its declaration environment.</summary>
public sealed class FunctionValue
{
    public required FunctionDecl Declaration { get; init; }
    public required ScriptEnvironment Closure { get; init; }
    public string Module { get; init; } = "";
}

/// <summary>A method bound to the instance it was read from.</summary>
public sealed record BoundMethodValue(FunctionValue Method, InstanceValue Receiver);

/// <summary>A built-in function; arguments are already evaluated.</summary>
public sealed record BuiltinFunctionValue(
    string Name,
    Func<Interpreter, IReadOnlyList<object?>, IReadOnlyDictionary<string, object?>?, object?> Invoke);

/// <summary>A user class with single inheritance.</summary>
public sealed class ClassValue
{
    readonly Dictionary<string, FunctionValue> methods = new(StringComparer.Ordinal);
    readonly List<(string Name, Expr Default)> fields = new();
    ClassValue? resolvedBase;
    bool resolvingBase;

    public required ClassDecl Declaration { get; init; }
    public required ScriptEnvironment Closure { get; init; }
    public string Module { get; init; } = "";

    public string Name => Declaration.Name;

    public void AddMethod(string name, FunctionValue method) => methods[name] = method;

    public void AddField(string name, Expr @default) => fields.Add((name, @default));

    public IReadOnlyList<(string Name, Expr Default)> OwnFields => fields;

    /// <summary>Base class resolved lazily: a class may derive from one declared later in the module.</summary>
    public ClassValue? Base
    {
        get
        {
            if (Declaration.BaseName == null || resolvingBase)
                return resolvedBase;
            if (resolvedBase != null)
                return resolvedBase;
            resolvingBase = true;
            try
            {
                resolvedBase = LookupClass(Closure, Declaration.BaseName);
                return resolvedBase;
            }
            finally
            {
                resolvingBase = false;
            }
        }
    }

    public FunctionValue? FindMethod(string name)
    {
        var seen = new HashSet<ClassValue>();
        ClassValue? current = this;
        while (current != null && seen.Add(current))
        {
            if (current.methods.TryGetValue(name, out FunctionValue? method))
                return method;
            current = current.Base;
        }

        return null;
    }

    /// <summary>Field defaults from the oldest base to this class, in declaration order.</summary>
    public List<(string Name, Expr Default, ClassValue Owner)> CollectFields()
    {
        var chain = new List<ClassValue>();
        var seen = new HashSet<ClassValue>();
        ClassValue? current = this;
        while (current != null && seen.Add(current))
        {
            chain.Add(current);
            current = current.Base;
        }

        var result = new List<(string, Expr, ClassValue)>();
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            foreach ((string name, Expr @default) in chain[i].fields)
                result.Add((name, @default, chain[i]));
        }

        return result;
    }

    internal static ClassValue? LookupClass(ScriptEnvironment environment, string name)
    {
        if (!environment.TryGet(name, out object? value))
            return null;
        return value as ClassValue;
    }
}

/// <summary>One object created from a class.</summary>
public sealed class InstanceValue
{
    public InstanceValue(ClassValue @class)
    {
        Class = @class;
    }

    public ClassValue Class { get; }
    public Dictionary<string, object?> Fields { get; } = new(StringComparer.Ordinal);
}

/// <summary>Lexical scope chain of the interpreter.</summary>
public sealed class ScriptEnvironment
{
    readonly Dictionary<string, object?> values = new(StringComparer.Ordinal);

    public ScriptEnvironment(ScriptEnvironment? parent = null)
    {
        Parent = parent;
    }

    public ScriptEnvironment? Parent { get; }

    public ScriptEnvironment Child() => new(this);

    public void Define(string name, object? value) => values[name] = value;

    public bool TryGetLocal(string name, out object? value) => values.TryGetValue(name, out value);

    public bool TryGet(string name, out object? value)
    {
        for (ScriptEnvironment? current = this; current != null; current = current.Parent)
        {
            if (current.values.TryGetValue(name, out value))
                return true;
        }

        value = null;
        return false;
    }

    /// <summary>Updates the nearest existing binding; false when the name is new.</summary>
    public bool Assign(string name, object? value)
    {
        for (ScriptEnvironment? current = this; current != null; current = current.Parent)
        {
            if (current.values.ContainsKey(name))
            {
                current.values[name] = value;
                return true;
            }
        }

        return false;
    }
}

/// <summary>Type rules, equality and display of cubic values (spec.md §4).</summary>
public static class CubicValue
{
    public static string TypeName(object? value) => value switch
    {
        null => "ничто",
        bool => "булево",
        long or double => "число",
        string => "строка",
        List<object?> => "список",
        CubicDict => "словарь",
        CubicRange => "диапазон",
        FunctionValue or BuiltinFunctionValue or BoundMethodValue => "функция",
        ClassValue => "класс",
        InstanceValue => "экземпляр",
        ICubicObject host => host.TypeName,
        _ => value.GetType().Name
    };

    public static bool IsNumber(object? value) => value is long or double;

    public static double ToDouble(object? value, string what)
    {
        return value switch
        {
            long integer => integer,
            double real => real,
            _ => throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "",
                SourceSpan.At(1, 1), what + ": ожидалось число, получено " + TypeName(value) + ".")
        };
    }

    public static long ToLong(object? value, string what)
    {
        if (value is long integer)
            return integer;
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "",
            SourceSpan.At(1, 1), what + ": ожидалось целое число, получено " + TypeName(value) + ".");
    }

    public static bool ToBool(object? value, string what)
    {
        if (value is bool flag)
            return flag;
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "",
            SourceSpan.At(1, 1), what + ": ожидалось булево, получено " + TypeName(value) + ".");
    }

    public static string Display(object? value)
    {
        switch (value)
        {
            case null:
                return "ничто";
            case bool flag:
                return flag ? "истина" : "ложь";
            case long integer:
                return integer.ToString(CultureInfo.InvariantCulture);
            case double real:
                return real.ToString("R", CultureInfo.InvariantCulture);
            case string text:
                return text;
            case CubicRange range:
                return range.From.ToString(CultureInfo.InvariantCulture) + ".."
                    + range.To.ToString(CultureInfo.InvariantCulture);
            case List<object?> list:
            {
                var builder = new StringBuilder("[");
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0)
                        builder.Append(", ");
                    AppendQuoted(builder, list[i]);
                }

                return builder.Append(']').ToString();
            }
            case CubicDict dict:
            {
                var builder = new StringBuilder("{");
                bool first = true;
                foreach (KeyValuePair<string, object?> pair in dict)
                {
                    if (!first)
                        builder.Append(", ");
                    first = false;
                    builder.Append(pair.Key).Append(": ");
                    AppendQuoted(builder, pair.Value);
                }

                return builder.Append('}').ToString();
            }
            case FunctionValue function:
                return "<функция " + function.Declaration.Name + ">";
            case BoundMethodValue bound:
                return "<метод " + bound.Method.Declaration.Name + ">";
            case BuiltinFunctionValue builtin:
                return "<встроенная " + builtin.Name + ">";
            case ClassValue @class:
                return "<класс " + @class.Name + ">";
            case InstanceValue instance:
                return "<экземпляр " + instance.Class.Name + ">";
            case ICubicObject host:
                return "<" + host.TypeName + ">";
            default:
                return value.ToString() ?? "";
        }
    }

    static void AppendQuoted(StringBuilder builder, object? value)
    {
        if (value is string text)
            builder.Append('"').Append(text).Append('"');
        else
            builder.Append(Display(value));
    }

    public static bool EqualsValue(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left is null || right is null)
            return false;
        if (IsNumber(left) && IsNumber(right))
        {
            if (left is long a && right is long b)
                return a == b;
            return ToDouble(left, "==") == ToDouble(right, "==");
        }

        if (left is bool lb && right is bool rb)
            return lb == rb;
        if (left is string ls && right is string rs)
            return string.Equals(ls, rs, StringComparison.Ordinal);
        if (left is CubicRange lr && right is CubicRange rr)
            return lr == rr;
        if (left is List<object?> ll && right is List<object?> rl)
        {
            if (ll.Count != rl.Count)
                return false;
            for (int i = 0; i < ll.Count; i++)
            {
                if (!EqualsValue(ll[i], rl[i]))
                    return false;
            }

            return true;
        }

        if (left is CubicDict ld && right is CubicDict rd)
        {
            if (ld.Count != rd.Count)
                return false;
            foreach (KeyValuePair<string, object?> pair in ld)
            {
                if (!rd.TryGet(pair.Key, out object? other) || !EqualsValue(pair.Value, other))
                    return false;
            }

            return true;
        }

        return false;
    }

    /// <summary>Converts resolved recipe literals (CLR lists/dicts) to script values.</summary>
    public static object? FromNative(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case List<object?> list:
                return list.Select(FromNative).ToList();
            case IReadOnlyList<object?> list:
                return list.Select(FromNative).ToList();
            case Dictionary<string, object?> dict:
                return FromNativeDict(dict);
            case IReadOnlyDictionary<string, object?> dict:
                return FromNativeDict(dict);
            default:
                return value;
        }
    }

    static CubicDict FromNativeDict(IEnumerable<KeyValuePair<string, object?>> dict)
    {
        var result = new CubicDict();
        foreach (KeyValuePair<string, object?> pair in dict)
            result.Set(pair.Key, FromNative(pair.Value));
        return result;
    }
}

/// <summary>Argument checks shared by builtins and host methods; errors get the call span later.</summary>
public static class CubicArgs
{
    public static void Count(IReadOnlyList<object?> args, int min, int max, string name)
    {
        if (args.Count < min || args.Count > max)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.ArgumentError, "", SourceSpan.At(1, 1),
                name + ": ожидалось аргументов " + (min == max ? min.ToString() : min + ".." + max)
                + ", передано " + args.Count + ".");
    }

    public static void Count(IReadOnlyList<object?> args, int count, string name) =>
        Count(args, count, count, name);

    public static long Integer(object? value, string what)
    {
        if (value is long integer)
            return integer;
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
            what + ": ожидалось целое число, получено " + CubicValue.TypeName(value) + ".");
    }

    public static int Coordinate(object? value, string what)
    {
        long coordinate = Integer(value, what);
        if (coordinate < int.MinValue || coordinate > int.MaxValue)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidCoordinate, "", SourceSpan.At(1, 1),
                what + ": координата вне допустимого диапазона: " + coordinate + ".");
        return (int)coordinate;
    }

    public static string Text(object? value, string what)
    {
        if (value is string text)
            return text;
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
            what + ": ожидалась строка, получено " + CubicValue.TypeName(value) + ".");
    }

    public static bool Flag(object? value, string what)
    {
        if (value is bool flag)
            return flag;
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
            what + ": ожидалось булево, получено " + CubicValue.TypeName(value) + ".");
    }
}
