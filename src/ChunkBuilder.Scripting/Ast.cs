using System.Globalization;
using System.Text;

namespace ChunkBuilder.Scripting;

// ---------------------------------------------------------------------------------------------
// AST of cubic script (spec.md §3) and of the recipe (spec.md §11).
// Every node keeps its SourceSpan so the resolver and the interpreter can report
// file/line/column. Records give structural equality for the golden AST tests.
// ---------------------------------------------------------------------------------------------

public interface IAstNode
{
    SourceSpan Span { get; }
}

// ---------------------------------------------------------------- expressions

public abstract record Expr(SourceSpan Span) : IAstNode;

public sealed record NumberExpr(SourceSpan Span, string Text) : Expr(Span);

public sealed record StringExpr(SourceSpan Span, string Value) : Expr(Span);

public sealed record BoolExpr(SourceSpan Span, bool Value) : Expr(Span);

public sealed record NullExpr(SourceSpan Span) : Expr(Span);

public sealed record NameExpr(SourceSpan Span, string Name) : Expr(Span);

public sealed record ListExpr(SourceSpan Span, IReadOnlyList<Expr> Items) : Expr(Span);

public sealed record DictEntry(SourceSpan Span, string Key, Expr Value) : IAstNode;

public sealed record DictExpr(SourceSpan Span, IReadOnlyList<DictEntry> Entries) : Expr(Span);

public sealed record RangeExpr(SourceSpan Span, Expr From, Expr To) : Expr(Span);

public enum BinaryOp
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
    And,
    Or,
    Equal,
    NotEqual,
    Less,
    Greater,
    LessEqual,
    GreaterEqual
}

public sealed record BinaryExpr(SourceSpan Span, BinaryOp Op, Expr Left, Expr Right) : Expr(Span);

public enum UnaryOp
{
    Negate,
    Not
}

public sealed record UnaryExpr(SourceSpan Span, UnaryOp Op, Expr Operand) : Expr(Span);

public sealed record MemberExpr(SourceSpan Span, Expr Target, string Name) : Expr(Span);

public sealed record IndexExpr(SourceSpan Span, Expr Target, Expr Index) : Expr(Span);

public sealed record CallArg(SourceSpan Span, string? Name, Expr Value) : IAstNode;

public sealed record CallExpr(SourceSpan Span, Expr Callee, IReadOnlyList<CallArg> Args) : Expr(Span);

// ---------------------------------------------------------------- statements

public abstract record Stmt(SourceSpan Span) : IAstNode;

public sealed record ParamStmt(SourceSpan Span, string Name, Expr Default) : Stmt(Span);

public abstract record AssignTarget(SourceSpan Span) : IAstNode;

public sealed record NameTarget(SourceSpan Span, string Name) : AssignTarget(Span);

public sealed record MemberTarget(SourceSpan Span, Expr Object, string Name) : AssignTarget(Span);

public sealed record IndexTarget(SourceSpan Span, Expr Object, Expr Index) : AssignTarget(Span);

public sealed record AssignStmt(SourceSpan Span, AssignTarget Target, Expr Value) : Stmt(Span);

public sealed record IfStmt(SourceSpan Span, Expr Condition, IReadOnlyList<Stmt> Then, IReadOnlyList<Stmt>? Else) : Stmt(Span);

public sealed record ForStmt(SourceSpan Span, string Name, Expr Sequence, IReadOnlyList<Stmt> Body) : Stmt(Span);

public sealed record WhileStmt(SourceSpan Span, Expr Condition, IReadOnlyList<Stmt> Body) : Stmt(Span);

public sealed record ReturnStmt(SourceSpan Span, Expr? Value) : Stmt(Span);

public sealed record ExprStmt(SourceSpan Span, Expr Expr) : Stmt(Span);

// ---------------------------------------------------------------- declarations

public sealed record DecoratorArg(SourceSpan Span, string Name, Expr Value) : IAstNode;

public sealed record Decorator(SourceSpan Span, string Name, IReadOnlyList<DecoratorArg> Args) : IAstNode;

public abstract record Decl(SourceSpan Span) : IAstNode;

public sealed record FunctionDecl(
    SourceSpan Span,
    string Name,
    IReadOnlyList<string> Parameters,
    IReadOnlyList<Stmt> Body) : Decl(Span);

public abstract record ClassMember(SourceSpan Span) : IAstNode;

public sealed record ParamMember(SourceSpan Span, string Name, Expr Default) : ClassMember(Span);

public sealed record MethodMember(SourceSpan Span, FunctionDecl Function) : ClassMember(Span);

public sealed record ClassDecl(
    SourceSpan Span,
    string Name,
    string? BaseName,
    IReadOnlyList<ClassMember> Members) : Decl(Span);

public sealed record ImportStmt(SourceSpan Span, string Path, string? Alias) : IAstNode;

/// <summary>One parsed .cubic module.</summary>
public sealed record Module(
    SourceSpan Span,
    IReadOnlyList<ImportStmt> Imports,
    IReadOnlyList<Decl> Declarations) : IAstNode;

/// <summary>A declaration together with the decorators written above it.</summary>
public sealed record DecoratedFunction(SourceSpan Span, IReadOnlyList<Decorator> Decorators, FunctionDecl Function) : Decl(Span);

public sealed record DecoratedClass(SourceSpan Span, IReadOnlyList<Decorator> Decorators, ClassDecl Class) : Decl(Span);

// ---------------------------------------------------------------- recipe

public abstract record RecipeEntry(SourceSpan Span) : IAstNode;

public sealed record ModeEntry(SourceSpan Span, bool Manual) : RecipeEntry(Span);

public sealed record LayersEntry(SourceSpan Span, IReadOnlyList<Expr> Layers) : RecipeEntry(Span);

public sealed record InstanceEntry(
    SourceSpan Span,
    string Name,
    string Generator,
    string? Layer,
    DictExpr? Parameters) : RecipeEntry(Span);

public sealed record Recipe(SourceSpan Span, IReadOnlyList<RecipeEntry> Entries) : IAstNode;

// ---------------------------------------------------------------- helpers

/// <summary>Compile-time literal values (parameter defaults, recipe arguments).</summary>
public static class Literals
{
    /// <summary>
    /// Converts a literal expression to a CLR value: long, double, string, bool, null,
    /// List&lt;object?&gt; or Dictionary&lt;string, object?&gt;. Non-literals return false.
    /// </summary>
    public static bool TryGet(Expr expr, out object? value)
    {
        switch (expr)
        {
            case NumberExpr number:
                value = ParseNumber(number.Text);
                return true;
            case StringExpr text:
                value = text.Value;
                return true;
            case BoolExpr flag:
                value = flag.Value;
                return true;
            case NullExpr:
                value = null;
                return true;
            case ListExpr list:
            {
                var items = new List<object?>(list.Items.Count);
                foreach (Expr item in list.Items)
                {
                    if (!TryGet(item, out object? itemValue))
                    {
                        value = null;
                        return false;
                    }

                    items.Add(itemValue);
                }

                value = items;
                return true;
            }
            case DictExpr dict:
            {
                var entries = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (DictEntry entry in dict.Entries)
                {
                    if (!TryGet(entry.Value, out object? entryValue))
                    {
                        value = null;
                        return false;
                    }

                    entries[entry.Key] = entryValue;
                }

                value = entries;
                return true;
            }
            default:
                value = null;
                return false;
        }
    }

    /// <summary>Integer when the text has no fraction, double otherwise (invariant culture).</summary>
    public static object ParseNumber(string text)
    {
        if (!text.Contains('.', StringComparison.Ordinal)
            && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
            return integer;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
            return real;
        return 0L;
    }

    /// <summary>Descriptor type name used by the UI parameter form (host-api.md §3).</summary>
    public static string TypeName(object? value) => value switch
    {
        bool => "bool",
        long or int or double or float => "number",
        string => "string",
        IReadOnlyList<object?> or List<object?> => "list",
        IReadOnlyDictionary<string, object?> or Dictionary<string, object?> => "dict",
        _ => "any"
    };

    /// <summary>True when a value fits a descriptor type ("any" accepts everything).</summary>
    public static bool MatchesType(string type, object? value) => type switch
    {
        "number" => value is long or int or double or float,
        "string" => value is string,
        "bool" => value is bool,
        "list" => value is IReadOnlyList<object?>,
        "dict" => value is IReadOnlyDictionary<string, object?>,
        _ => true
    };

    /// <summary>Deep copy of literal lists/dicts so instances never share mutable defaults.</summary>
    public static object? Clone(object? value) => value switch
    {
        List<object?> list => list.Select(Clone).ToList(),
        IReadOnlyList<object?> list => list.Select(Clone).ToList(),
        Dictionary<string, object?> dict => CloneDict(dict),
        IReadOnlyDictionary<string, object?> dict => CloneDict(dict),
        _ => value
    };

    static Dictionary<string, object?> CloneDict(IEnumerable<KeyValuePair<string, object?>> dict)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object?> pair in dict)
            copy[pair.Key] = Clone(pair.Value);
        return copy;
    }
}

/// <summary>
/// Canonical one-line-per-node dump of an AST. Used by the golden tests and by
/// <c>cubic check --ast</c>-style debugging; Russian and English spellings of the same
/// program must produce identical dumps.
/// </summary>
public static class AstPrinter
{
    public static string Print(IAstNode node)
    {
        var builder = new StringBuilder();
        Write(builder, node, 0);
        return builder.ToString();
    }

    static void Line(StringBuilder builder, int depth, string text)
    {
        builder.Append(' ', depth * 2);
        builder.Append(text);
        builder.Append('\n');
    }

    static string Op(BinaryOp op) => op switch
    {
        BinaryOp.Add => "+",
        BinaryOp.Subtract => "-",
        BinaryOp.Multiply => "*",
        BinaryOp.Divide => "/",
        BinaryOp.Modulo => "%",
        BinaryOp.And => "and",
        BinaryOp.Or => "or",
        BinaryOp.Equal => "==",
        BinaryOp.NotEqual => "!=",
        BinaryOp.Less => "<",
        BinaryOp.Greater => ">",
        BinaryOp.LessEqual => "<=",
        BinaryOp.GreaterEqual => ">=",
        _ => op.ToString()
    };

    static string Quote(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    static void Write(StringBuilder builder, IAstNode node, int depth)
    {
        switch (node)
        {
            case Module module:
                Line(builder, depth, "Module");
                foreach (ImportStmt import in module.Imports)
                    Write(builder, import, depth + 1);
                foreach (Decl decl in module.Declarations)
                    Write(builder, decl, depth + 1);
                break;
            case ImportStmt import:
                Line(builder, depth, "Import " + Quote(import.Path)
                    + (import.Alias == null ? "" : " as " + import.Alias));
                break;
            case DecoratedFunction decorated:
                foreach (Decorator decorator in decorated.Decorators)
                    Write(builder, decorator, depth);
                Write(builder, decorated.Function, depth);
                break;
            case DecoratedClass decorated:
                foreach (Decorator decorator in decorated.Decorators)
                    Write(builder, decorator, depth);
                Write(builder, decorated.Class, depth);
                break;
            case Decorator decorator:
                Line(builder, depth, "Decorator " + decorator.Name);
                foreach (DecoratorArg arg in decorator.Args)
                {
                    Line(builder, depth + 1, "Arg " + arg.Name);
                    Write(builder, arg.Value, depth + 2);
                }

                break;
            case FunctionDecl function:
                Line(builder, depth, "Function " + function.Name
                    + "(" + string.Join(", ", function.Parameters) + ")");
                foreach (Stmt statement in function.Body)
                    Write(builder, statement, depth + 1);
                break;
            case ClassDecl @class:
                Line(builder, depth, "Class " + @class.Name
                    + (@class.BaseName == null ? "" : "(" + @class.BaseName + ")"));
                foreach (ClassMember member in @class.Members)
                    Write(builder, member, depth + 1);
                break;
            case ParamMember parameter:
                Line(builder, depth, "Param " + parameter.Name);
                Write(builder, parameter.Default, depth + 1);
                break;
            case MethodMember method:
                Write(builder, method.Function, depth);
                break;
            case ParamStmt parameter:
                Line(builder, depth, "Param " + parameter.Name);
                Write(builder, parameter.Default, depth + 1);
                break;
            case AssignStmt assign:
                Line(builder, depth, "Assign");
                Write(builder, assign.Target, depth + 1);
                Write(builder, assign.Value, depth + 1);
                break;
            case NameTarget target:
                Line(builder, depth, "Name " + target.Name);
                break;
            case MemberTarget target:
                Line(builder, depth, "Member " + target.Name);
                Write(builder, target.Object, depth + 1);
                break;
            case IndexTarget target:
                Line(builder, depth, "Index");
                Write(builder, target.Object, depth + 1);
                Write(builder, target.Index, depth + 1);
                break;
            case IfStmt branch:
                Line(builder, depth, "If");
                Write(builder, branch.Condition, depth + 1);
                Line(builder, depth + 1, "Then");
                foreach (Stmt statement in branch.Then)
                    Write(builder, statement, depth + 2);
                if (branch.Else != null)
                {
                    Line(builder, depth + 1, "Else");
                    foreach (Stmt statement in branch.Else)
                        Write(builder, statement, depth + 2);
                }

                break;
            case ForStmt loop:
                Line(builder, depth, "For " + loop.Name);
                Write(builder, loop.Sequence, depth + 1);
                foreach (Stmt statement in loop.Body)
                    Write(builder, statement, depth + 1);
                break;
            case WhileStmt loop:
                Line(builder, depth, "While");
                Write(builder, loop.Condition, depth + 1);
                foreach (Stmt statement in loop.Body)
                    Write(builder, statement, depth + 1);
                break;
            case ReturnStmt ret:
                Line(builder, depth, "Return");
                if (ret.Value != null)
                    Write(builder, ret.Value, depth + 1);
                break;
            case ExprStmt statement:
                Line(builder, depth, "Expr");
                Write(builder, statement.Expr, depth + 1);
                break;
            case NumberExpr number:
                Line(builder, depth, "Number " + number.Text);
                break;
            case StringExpr text:
                Line(builder, depth, "String " + Quote(text.Value));
                break;
            case BoolExpr flag:
                Line(builder, depth, flag.Value ? "Bool true" : "Bool false");
                break;
            case NullExpr:
                Line(builder, depth, "Null");
                break;
            case NameExpr name:
                Line(builder, depth, "Name " + name.Name);
                break;
            case ListExpr list:
                Line(builder, depth, "List");
                foreach (Expr item in list.Items)
                    Write(builder, item, depth + 1);
                break;
            case DictExpr dict:
                Line(builder, depth, "Dict");
                foreach (DictEntry entry in dict.Entries)
                {
                    Line(builder, depth + 1, "Entry " + Quote(entry.Key));
                    Write(builder, entry.Value, depth + 2);
                }

                break;
            case RangeExpr range:
                Line(builder, depth, "Range");
                Write(builder, range.From, depth + 1);
                Write(builder, range.To, depth + 1);
                break;
            case BinaryExpr binary:
                Line(builder, depth, "Binary " + Op(binary.Op));
                Write(builder, binary.Left, depth + 1);
                Write(builder, binary.Right, depth + 1);
                break;
            case UnaryExpr unary:
                Line(builder, depth, "Unary " + (unary.Op == UnaryOp.Negate ? "-" : "not"));
                Write(builder, unary.Operand, depth + 1);
                break;
            case MemberExpr member:
                Line(builder, depth, "Member " + member.Name);
                Write(builder, member.Target, depth + 1);
                break;
            case IndexExpr index:
                Line(builder, depth, "Index");
                Write(builder, index.Target, depth + 1);
                Write(builder, index.Index, depth + 1);
                break;
            case CallExpr call:
                Line(builder, depth, "Call");
                Write(builder, call.Callee, depth + 1);
                foreach (CallArg arg in call.Args)
                {
                    Line(builder, depth + 1, "Arg" + (arg.Name == null ? "" : " " + arg.Name));
                    Write(builder, arg.Value, depth + 2);
                }

                break;
            case Recipe recipe:
                Line(builder, depth, "Recipe");
                foreach (RecipeEntry entry in recipe.Entries)
                    Write(builder, entry, depth + 1);
                break;
            case ModeEntry mode:
                Line(builder, depth, "Mode " + (mode.Manual ? "manual" : "auto"));
                break;
            case LayersEntry layers:
                Line(builder, depth, "Layers");
                foreach (Expr layer in layers.Layers)
                    Write(builder, layer, depth + 1);
                break;
            case InstanceEntry instance:
                Line(builder, depth, "Use " + instance.Name + " = " + Quote(instance.Generator)
                    + (instance.Layer == null ? "" : " in " + Quote(instance.Layer)));
                if (instance.Parameters != null)
                    Write(builder, instance.Parameters, depth + 1);
                break;
            default:
                Line(builder, depth, node.GetType().Name);
                break;
        }
    }
}
