namespace ChunkBuilder.Scripting;

/// <summary>
/// Services the interpreter needs from its embedding: output, cancellation, randomness,
/// noise, hashing and build archives. The defaults are inert; the runner overrides them
/// at S5-S7 and the unit tests use a recording subclass.
/// </summary>
public abstract class InterpreterContext
{
    public virtual void Print(string text)
    {
    }

    public virtual void CheckCancellation()
    {
    }

    public virtual long NextRandom(long from, long to) =>
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
            "Случайность недоступна в этом контексте.");

    public virtual double Noise(int dimensions, double x, double y, double z) =>
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
            "Шум недоступен в этом контексте.");

    public virtual long Hash(long x, long y, long z) =>
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
            "Хеш недоступен в этом контексте.");

    public virtual object? CreateBuild(string path) =>
        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
            "Постройки недоступны в этом контексте.");
}

/// <summary>
/// Tree-walking interpreter of cubic script (spec.md §4). Values are CLR objects:
/// long/double, string, bool, null, List&lt;object?&gt;, CubicDict, CubicRange and the
/// user/host entities from Values.cs. Each chunk execution gets a fresh child scope;
/// a depth guard turns runaway recursion into a normal runtime error.
/// </summary>
public sealed class Interpreter
{
    public const int MaxCallDepth = 512;

    readonly ScriptUnit unit;
    readonly InterpreterContext context;
    readonly ScriptEnvironment builtins = new();
    readonly Dictionary<string, ScriptEnvironment> modules = new(StringComparer.Ordinal);
    int callDepth;
    long steps;
    string currentModule = "";

    public Interpreter(ScriptUnit unit, InterpreterContext context)
    {
        this.unit = unit ?? throw new ArgumentNullException(nameof(unit));
        this.context = context ?? throw new ArgumentNullException(nameof(context));
        Builtins.Register(builtins, this);
        foreach (KeyValuePair<string, Module> module in unit.Modules.OrderBy(m => m.Key, StringComparer.Ordinal))
            DefineModule(module.Key, module.Value);
    }

    public InterpreterContext Context => context;

    public ScriptEnvironment BuiltinEnvironment => builtins;

    public ScriptEnvironment? ModuleEnvironment(string modulePath) =>
        modules.TryGetValue(modulePath, out ScriptEnvironment? environment) ? environment : null;

    public FunctionValue? FindFunction(string modulePath, string name)
    {
        if (!modules.TryGetValue(modulePath, out ScriptEnvironment? environment))
            return null;
        return environment.TryGet(name, out object? value) ? value as FunctionValue : null;
    }

    public ClassValue? FindClass(string modulePath, string name)
    {
        if (!modules.TryGetValue(modulePath, out ScriptEnvironment? environment))
            return null;
        return environment.TryGet(name, out object? value) ? value as ClassValue : null;
    }

    // ---------------------------------------------------------------- definitions

    void DefineModule(string modulePath, Module module)
    {
        var environment = new ScriptEnvironment(builtins);
        modules[modulePath] = environment;
        foreach (Decl declaration in module.Declarations)
            DefineDeclaration(declaration, environment, modulePath);
    }

    void DefineDeclaration(Decl declaration, ScriptEnvironment environment, string modulePath)
    {
        switch (declaration)
        {
            case DecoratedFunction decorated:
                DefineFunction(decorated.Function, environment, modulePath);
                break;
            case DecoratedClass decoratedClass:
                DefineClass(decoratedClass.Class, environment, modulePath);
                break;
            case FunctionDecl function:
                DefineFunction(function, environment, modulePath);
                break;
            case ClassDecl @class:
                DefineClass(@class, environment, modulePath);
                break;
        }
    }

    void DefineFunction(FunctionDecl declaration, ScriptEnvironment environment, string modulePath)
    {
        environment.Define(declaration.Name, new FunctionValue
        {
            Declaration = declaration,
            Closure = environment,
            Module = modulePath
        });
    }

    void DefineClass(ClassDecl declaration, ScriptEnvironment environment, string modulePath)
    {
        var @class = new ClassValue
        {
            Declaration = declaration,
            Closure = environment,
            Module = modulePath
        };
        foreach (ClassMember member in declaration.Members)
        {
            switch (member)
            {
                case ParamMember parameter:
                    @class.AddField(parameter.Name, parameter.Default);
                    break;
                case MethodMember method:
                    @class.AddMethod(method.Function.Name, new FunctionValue
                    {
                        Declaration = method.Function,
                        Closure = environment,
                        Module = modulePath
                    });
                    break;
            }
        }

        environment.Define(declaration.Name, @class);
    }

    // ---------------------------------------------------------------- calls

    public object? CallByName(string modulePath, string name, params object?[] arguments)
    {
        FunctionValue? function = FindFunction(modulePath, name);
        if (function == null)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.UndefinedName, modulePath,
                SourceSpan.At(1, 1), "Функция не найдена: " + name + ".");
        return CallFunction(function, arguments, null);
    }

    public object? CallFunction(FunctionValue function, IReadOnlyList<object?> positional,
        IReadOnlyDictionary<string, object?>? named = null)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(positional);
        var environment = new ScriptEnvironment(function.Closure);
        BindParameters(function.Declaration.Parameters, positional, named, environment,
            function.Declaration.Span, function.Module);
        return ExecuteFunction(function.Declaration, environment, function.Module);
    }

    /// <summary>
    /// Executes a function body in an existing scope. The engine uses this for
    /// state="run" instances, whose scope must survive between chunks.
    /// </summary>
    public object? RunFunctionBody(FunctionDecl declaration, ScriptEnvironment environment, string modulePath)
        => ExecuteFunction(declaration, environment, modulePath);

    object? ExecuteFunction(FunctionDecl declaration, ScriptEnvironment environment, string modulePath)    {
        if (callDepth >= MaxCallDepth)
            throw Error(ScriptDiagnosticCodes.RecursionLimit, declaration.Span,
                "Слишком глубокая рекурсия (больше " + MaxCallDepth + " вызовов).");

        callDepth++;
        string previous = currentModule;
        currentModule = modulePath;
        try
        {
            try
            {
                ExecuteBlock(declaration.Body, environment);
                return null;
            }
            catch (ReturnSignal signal)
            {
                return signal.Value;
            }
        }
        finally
        {
            currentModule = previous;
            callDepth--;
        }
    }

    void BindParameters(IReadOnlyList<string> parameters, IReadOnlyList<object?> positional,
        IReadOnlyDictionary<string, object?>? named, ScriptEnvironment environment, SourceSpan span, string modulePath)
    {
        if (positional.Count > parameters.Count)
            throw Error(ScriptDiagnosticCodes.ArgumentError, span,
                "Слишком много аргументов: ожидалось не больше " + parameters.Count
                + ", передано " + positional.Count + ".");

        for (int i = 0; i < positional.Count; i++)
            environment.Define(parameters[i], positional[i]);

        if (named == null)
            return;

        foreach (KeyValuePair<string, object?> pair in named)
        {
            if (!parameters.Contains(pair.Key, StringComparer.Ordinal))
                throw Error(ScriptDiagnosticCodes.ArgumentError, span,
                    "Неизвестный именованный аргумент: " + pair.Key + ".");
            if (positional.Count > 0 && parameters.Take(positional.Count).Contains(pair.Key, StringComparer.Ordinal))
                throw Error(ScriptDiagnosticCodes.ArgumentError, span,
                    "Аргумент «" + pair.Key + "» передан дважды.");
            environment.Define(pair.Key, pair.Value);
        }
    }

    public InstanceValue Instantiate(ClassValue @class, IReadOnlyList<object?> positional,
        IReadOnlyDictionary<string, object?>? named)
    {
        ArgumentNullException.ThrowIfNull(@class);
        var instance = new InstanceValue(@class);
        List<(string Name, Expr Default, ClassValue Owner)> fields = @class.CollectFields();
        int position = 0;
        var used = new HashSet<string>(StringComparer.Ordinal);
        string previous = currentModule;
        currentModule = @class.Module;
        try
        {
            foreach ((string name, Expr @default, ClassValue owner) in fields)
            {
                object? value;
                if (position < positional.Count)
                {
                    value = positional[position++];
                }
                else if (named != null && named.TryGetValue(name, out object? namedValue))
                {
                    value = namedValue;
                }
                else
                {
                    value = Eval(@default, owner.Closure);
                }

                used.Add(name);
                instance.Fields[name] = value;
            }
        }
        finally
        {
            currentModule = previous;
        }

        if (position < positional.Count)
            throw Error(ScriptDiagnosticCodes.ArgumentError, @class.Declaration.Span,
                "Слишком много аргументов при создании «" + @class.Name + "».");

        if (named != null)
        {
            foreach (string key in named.Keys)
            {
                if (!used.Contains(key))
                    throw Error(ScriptDiagnosticCodes.ArgumentError, @class.Declaration.Span,
                        "У класса «" + @class.Name + "» нет параметра «" + key + "».");
            }
        }

        return instance;
    }

    public object? InvokeValue(object? callee, IReadOnlyList<object?> positional,
        IReadOnlyDictionary<string, object?>? named, SourceSpan span)
    {
        switch (callee)
        {
            case FunctionValue function:
                return CallFunction(function, positional, named);
            case BoundMethodValue bound:
            {
                var arguments = new List<object?>(positional.Count + 1);
                if (bound.Method.Declaration.Parameters.Count > 0
                    && bound.Method.Declaration.Parameters[0] == "self")
                    arguments.Add(bound.Receiver);
                arguments.AddRange(positional);
                return CallFunction(bound.Method, arguments, named);
            }
            case BuiltinFunctionValue builtin:
                return builtin.Invoke(this, positional, named);
            case ClassValue @class:
                return Instantiate(@class, positional, named);
            default:
                throw Error(ScriptDiagnosticCodes.NotCallable, span,
                    "Значение не вызывается: " + CubicValue.TypeName(callee) + ".");
        }
    }

    // ---------------------------------------------------------------- statements

    void ExecuteBlock(IReadOnlyList<Stmt> statements, ScriptEnvironment environment)
    {
        foreach (Stmt statement in statements)
            Execute(statement, environment);
    }

    void Execute(Stmt statement, ScriptEnvironment environment)
    {
        Step();
        switch (statement)
        {
            case ParamStmt parameter:
                if (!environment.TryGetLocal(parameter.Name, out _))
                    environment.Define(parameter.Name, Eval(parameter.Default, environment));
                break;
            case AssignStmt assign:
                Assign(assign.Target, Eval(assign.Value, environment), environment);
                break;
            case IfStmt branch:
                if (RequireBool(Eval(branch.Condition, environment), branch.Condition.Span, "Условие «если»"))
                    ExecuteBlock(branch.Then, environment.Child());
                else if (branch.Else != null)
                    ExecuteBlock(branch.Else, environment.Child());
                break;
            case ForStmt loop:
            {
                object? sequence = Eval(loop.Sequence, environment);
                foreach (object? item in Iterate(sequence, loop.Span))
                {
                    Step();
                    ScriptEnvironment iteration = environment.Child();
                    iteration.Define(loop.Name, item);
                    ExecuteBlock(loop.Body, iteration);
                }

                break;
            }
            case WhileStmt loop:
                while (true)
                {
                    Step();
                    if (!RequireBool(Eval(loop.Condition, environment), loop.Condition.Span, "Условие «пока»"))
                        break;
                    ExecuteBlock(loop.Body, environment.Child());
                }

                break;
            case ReturnStmt ret:
                throw new ReturnSignal(ret.Value == null ? null : Eval(ret.Value, environment));
            case ExprStmt expression:
                Eval(expression.Expr, environment);
                break;
        }
    }

    void Assign(AssignTarget target, object? value, ScriptEnvironment environment)
    {
        switch (target)
        {
            case NameTarget name:
                if (!environment.Assign(name.Name, value))
                    environment.Define(name.Name, value);
                break;
            case MemberTarget member:
            {
                object? instance = Eval(member.Object, environment);
                AssignMember(instance, member.Name, value, member.Span);
                break;
            }
            case IndexTarget index:
            {
                object? container = Eval(index.Object, environment);
                object? key = Eval(index.Index, environment);
                AssignIndex(container, key, value, index.Span);
                break;
            }
        }
    }

    void AssignMember(object? instance, string name, object? value, SourceSpan span)
    {
        switch (instance)
        {
            case InstanceValue scriptInstance:
                scriptInstance.Fields[name] = value;
                return;
            case ICubicObject host:
                if (host.TrySetMember(name, value, out string? error))
                    return;
                throw Error(ScriptDiagnosticCodes.UndefinedMember, span,
                    error ?? ("Нельзя записать поле «" + name + "» у " + host.TypeName + "."));
            default:
                throw Error(ScriptDiagnosticCodes.UndefinedMember, span,
                    "Нельзя записать поле «" + name + "» у " + CubicValue.TypeName(instance) + ".");
        }
    }

    void AssignIndex(object? container, object? key, object? value, SourceSpan span)
    {
        switch (container)
        {
            case List<object?> list:
            {
                long index = RequireLong(key, span, "Индекс списка");
                if (index < 0 || index >= list.Count)
                    throw Error(ScriptDiagnosticCodes.IndexOutOfRange, span,
                        "Индекс " + index + " вне списка длиной " + list.Count + ".");
                list[(int)index] = value;
                return;
            }
            case CubicDict dict:
            {
                if (key is not string text)
                    throw Error(ScriptDiagnosticCodes.TypeError, span,
                        "Ключ словаря должен быть строкой, получено " + CubicValue.TypeName(key) + ".");
                dict.Set(text, value);
                return;
            }
            default:
                throw Error(ScriptDiagnosticCodes.InvalidAssignment, span,
                    "Нельзя присвоить по индексу у " + CubicValue.TypeName(container) + ".");
        }
    }

    // ---------------------------------------------------------------- expressions

    public object? Eval(Expr expression, ScriptEnvironment environment)
    {
        Step();
        try
        {
            return EvalCore(expression, environment);
        }
        catch (ScriptRuntimeException exception) when (exception.Module.Length == 0)
        {
            throw new ScriptRuntimeException(exception.Code, currentModule, expression.Span, exception.Message);
        }
    }

    object? EvalCore(Expr expression, ScriptEnvironment environment)
    {
        switch (expression)
        {
            case NumberExpr number:
                return Literals.ParseNumber(number.Text);
            case StringExpr text:
                return text.Value;
            case BoolExpr flag:
                return flag.Value;
            case NullExpr:
                return null;
            case NameExpr name:
                if (environment.TryGet(name.Name, out object? value))
                    return value;
                throw Error(ScriptDiagnosticCodes.UndefinedName, name.Span,
                    "Неизвестное имя: " + name.Name + ".");
            case ListExpr list:
                return list.Items.Select(item => Eval(item, environment)).ToList();
            case DictExpr dict:
            {
                var result = new CubicDict();
                foreach (DictEntry entry in dict.Entries)
                    result.Set(entry.Key, Eval(entry.Value, environment));
                return result;
            }
            case RangeExpr range:
            {
                long from = RequireLong(Eval(range.From, environment), range.From.Span, "Начало диапазона");
                long to = RequireLong(Eval(range.To, environment), range.To.Span, "Конец диапазона");
                return new CubicRange(from, to);
            }
            case BinaryExpr binary:
                return EvalBinary(binary, environment);
            case UnaryExpr unary:
                return EvalUnary(unary, environment);
            case MemberExpr member:
                return EvalMember(Eval(member.Target, environment), member.Name, member.Span);
            case IndexExpr index:
                return EvalIndex(Eval(index.Target, environment), Eval(index.Index, environment), index.Span);
            case CallExpr call:
                return EvalCall(call, environment);
            default:
                throw Error(ScriptDiagnosticCodes.RuntimeError, expression.Span,
                    "Неизвестное выражение: " + expression.GetType().Name + ".");
        }
    }

    object? EvalBinary(BinaryExpr binary, ScriptEnvironment environment)
    {
        if (binary.Op == BinaryOp.And)
        {
            bool left = RequireBool(Eval(binary.Left, environment), binary.Left.Span, "«и»");
            return left && RequireBool(Eval(binary.Right, environment), binary.Right.Span, "«и»");
        }

        if (binary.Op == BinaryOp.Or)
        {
            bool left = RequireBool(Eval(binary.Left, environment), binary.Left.Span, "«или»");
            return left || RequireBool(Eval(binary.Right, environment), binary.Right.Span, "«или»");
        }

        object? a = Eval(binary.Left, environment);
        object? b = Eval(binary.Right, environment);
        try
        {
            return ApplyBinary(binary.Op, a, b);
        }
        catch (ScriptRuntimeException exception) when (exception.Module.Length == 0)
        {
            throw new ScriptRuntimeException(exception.Code, currentModule, binary.Span, exception.Message);
        }
    }

    static object? ApplyBinary(BinaryOp op, object? a, object? b)
    {
        switch (op)
        {
            case BinaryOp.Add:
                if (a is string sa && b is string sb)
                    return sa + sb;
                return AddNumbers(a, b);
            case BinaryOp.Subtract:
                return SubtractNumbers(a, b);
            case BinaryOp.Multiply:
                return MultiplyNumbers(a, b);
            case BinaryOp.Divide:
            {
                RequireNumbers(a, b);
                if (CubicValue.ToDouble(b, "/") == 0)
                    throw new ScriptRuntimeException(ScriptDiagnosticCodes.DivisionByZero, "",
                        SourceSpan.At(1, 1), "Деление на ноль.");
                return CubicValue.ToDouble(a, "/") / CubicValue.ToDouble(b, "/");
            }
            case BinaryOp.Modulo:
            {
                RequireNumbers(a, b);
                if (a is long la && b is long lb)
                {
                    if (lb == 0)
                        throw new ScriptRuntimeException(ScriptDiagnosticCodes.DivisionByZero, "",
                            SourceSpan.At(1, 1), "Остаток от деления на ноль.");
                    return la % lb;
                }

                double da = CubicValue.ToDouble(a, "%");
                double db = CubicValue.ToDouble(b, "%");
                if (db == 0)
                    throw new ScriptRuntimeException(ScriptDiagnosticCodes.DivisionByZero, "",
                        SourceSpan.At(1, 1), "Остаток от деления на ноль.");
                return da % db;
            }
            case BinaryOp.Equal:
                return CubicValue.EqualsValue(a, b);
            case BinaryOp.NotEqual:
                return !CubicValue.EqualsValue(a, b);
            case BinaryOp.Less:
            case BinaryOp.Greater:
            case BinaryOp.LessEqual:
            case BinaryOp.GreaterEqual:
                return Compare(op, a, b);
            default:
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                    SourceSpan.At(1, 1), "Неизвестная операция: " + op + ".");
        }
    }

    static void RequireNumbers(object? a, object? b)
    {
        if (!CubicValue.IsNumber(a) || !CubicValue.IsNumber(b))
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
                "Ожидались числа, получено " + CubicValue.TypeName(a) + " и " + CubicValue.TypeName(b) + ".");
    }

    static object AddNumbers(object? a, object? b)
    {
        RequireNumbers(a, b);
        if (a is long x && b is long y)
        {
            try
            {
                return checked(x + y);
            }
            catch (OverflowException)
            {
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                    SourceSpan.At(1, 1), "Переполнение при сложении.");
            }
        }

        return CubicValue.ToDouble(a, "+") + CubicValue.ToDouble(b, "+");
    }

    static object SubtractNumbers(object? a, object? b)
    {
        RequireNumbers(a, b);
        if (a is long x && b is long y)
        {
            try
            {
                return checked(x - y);
            }
            catch (OverflowException)
            {
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                    SourceSpan.At(1, 1), "Переполнение при вычитании.");
            }
        }

        return CubicValue.ToDouble(a, "-") - CubicValue.ToDouble(b, "-");
    }

    static object MultiplyNumbers(object? a, object? b)
    {
        RequireNumbers(a, b);
        if (a is long x && b is long y)
        {
            try
            {
                return checked(x * y);
            }
            catch (OverflowException)
            {
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                    SourceSpan.At(1, 1), "Переполнение при умножении.");
            }
        }

        return CubicValue.ToDouble(a, "*") * CubicValue.ToDouble(b, "*");
    }

    static bool Compare(BinaryOp op, object? a, object? b)
    {
        int comparison;
        if (CubicValue.IsNumber(a) && CubicValue.IsNumber(b))
        {
            comparison = a is long x && b is long y
                ? x.CompareTo(y)
                : CubicValue.ToDouble(a, "сравнение").CompareTo(CubicValue.ToDouble(b, "сравнение"));
        }
        else if (a is string sa && b is string sb)
        {
            comparison = string.CompareOrdinal(sa, sb);
        }
        else
        {
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
                "Нельзя сравнить " + CubicValue.TypeName(a) + " и " + CubicValue.TypeName(b) + ".");
        }

        return op switch
        {
            BinaryOp.Less => comparison < 0,
            BinaryOp.Greater => comparison > 0,
            BinaryOp.LessEqual => comparison <= 0,
            _ => comparison >= 0
        };
    }

    object? EvalUnary(UnaryExpr unary, ScriptEnvironment environment)
    {
        object? operand = Eval(unary.Operand, environment);
        if (unary.Op == UnaryOp.Not)
            return !RequireBool(operand, unary.Operand.Span, "«не»");

        if (operand is long integer)
        {
            if (integer == long.MinValue)
                throw Error(ScriptDiagnosticCodes.RuntimeError, unary.Span, "Переполнение при отрицании.");
            return -integer;
        }

        if (operand is double real)
            return -real;

        throw Error(ScriptDiagnosticCodes.TypeError, unary.Span,
            "Унарный минус ожидает число, получено " + CubicValue.TypeName(operand) + ".");
    }

    object? EvalMember(object? target, string name, SourceSpan span)
    {
        switch (target)
        {
            case InstanceValue instance:
            {
                FunctionValue? method = instance.Class.FindMethod(name);
                if (method != null)
                    return new BoundMethodValue(method, instance);
                if (instance.Fields.TryGetValue(name, out object? field))
                    return field;
                throw Error(ScriptDiagnosticCodes.UndefinedMember, span,
                    "У экземпляра «" + instance.Class.Name + "» нет поля или метода «" + name + "».");
            }
            case ICubicObject host:
                if (host.TryGetMember(name, out object? value))
                    return value;
                throw Error(ScriptDiagnosticCodes.UndefinedMember, span,
                    "У " + host.TypeName + " нет члена «" + name + "».");
            default:
                throw Error(ScriptDiagnosticCodes.UndefinedMember, span,
                    "У " + CubicValue.TypeName(target) + " нет члена «" + name + "».");
        }
    }

    object? EvalIndex(object? target, object? index, SourceSpan span)
    {
        switch (target)
        {
            case List<object?> list:
            {
                long i = RequireLong(index, span, "Индекс списка");
                if (i < 0 || i >= list.Count)
                    throw Error(ScriptDiagnosticCodes.IndexOutOfRange, span,
                        "Индекс " + i + " вне списка длиной " + list.Count + ".");
                return list[(int)i];
            }
            case string text:
            {
                long i = RequireLong(index, span, "Индекс строки");
                if (i < 0 || i >= text.Length)
                    throw Error(ScriptDiagnosticCodes.IndexOutOfRange, span,
                        "Индекс " + i + " вне строки длиной " + text.Length + ".");
                return text[(int)i].ToString();
            }
            case CubicDict dict:
            {
                if (index is not string key)
                    throw Error(ScriptDiagnosticCodes.TypeError, span,
                        "Ключ словаря должен быть строкой, получено " + CubicValue.TypeName(index) + ".");
                if (!dict.TryGet(key, out object? value))
                    throw Error(ScriptDiagnosticCodes.IndexOutOfRange, span,
                        "В словаре нет ключа «" + key + "».");
                return value;
            }
            default:
                throw Error(ScriptDiagnosticCodes.TypeError, span,
                    "Индексация недоступна для " + CubicValue.TypeName(target) + ".");
        }
    }

    object? EvalCall(CallExpr call, ScriptEnvironment environment)
    {
        object? callee = Eval(call.Callee, environment);
        var positional = new List<object?>();
        var named = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (CallArg argument in call.Args)
        {
            object? value = Eval(argument.Value, environment);
            if (argument.Name == null)
            {
                positional.Add(value);
            }
            else if (!named.TryAdd(argument.Name, value))
            {
                throw Error(ScriptDiagnosticCodes.ArgumentError, argument.Span,
                    "Именованный аргумент «" + argument.Name + "» передан дважды.");
            }
        }

        return InvokeValue(callee, positional, named, call.Span);
    }

    IEnumerable<object?> Iterate(object? sequence, SourceSpan span)
    {
        switch (sequence)
        {
            case CubicRange range:
                if (range.To < range.From)
                    yield break;
                long current = range.From;
                while (true)
                {
                    yield return current;
                    if (current == range.To)
                        yield break;
                    current++;
                }

            case List<object?> list:
                foreach (object? item in list)
                    yield return item;
                yield break;
            case string text:
                foreach (char c in text)
                    yield return c.ToString();
                yield break;
            case CubicDict dict:
                foreach (string key in dict.Keys)
                    yield return key;
                yield break;
            default:
                throw Error(ScriptDiagnosticCodes.InvalidIteration, span,
                    "Нельзя перебирать " + CubicValue.TypeName(sequence) + ".");
        }
    }

    // ---------------------------------------------------------------- helpers

    void Step()
    {
        steps++;
        if ((steps & 4095) == 0)
            context.CheckCancellation();
    }

    bool RequireBool(object? value, SourceSpan span, string what)
    {
        if (value is bool flag)
            return flag;
        throw Error(ScriptDiagnosticCodes.TypeError, span,
            what + ": ожидалось булево, получено " + CubicValue.TypeName(value) + ".");
    }

    long RequireLong(object? value, SourceSpan span, string what)
    {
        if (value is long integer)
            return integer;
        throw Error(ScriptDiagnosticCodes.TypeError, span,
            what + ": ожидалось целое число, получено " + CubicValue.TypeName(value) + ".");
    }

    ScriptRuntimeException Error(string code, SourceSpan span, string message) =>
        new(code, currentModule, span, message);

    sealed class ReturnSignal : Exception
    {
        public ReturnSignal(object? value)
        {
            Value = value;
        }

        public object? Value { get; }
    }
}
