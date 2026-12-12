using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ParserTests
{
    static Module ParseModule(string source, string file = "скрипт.cubic")
    {
        ParseResult result = ScriptParser.ParseScript(file, source);
        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.NotNull(result.Module);
        return result.Module!;
    }

    static Recipe ParseRecipe(string source, string file = "рецепт.cubic")
    {
        ParseResult result = ScriptParser.ParseRecipe(file, source);
        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.NotNull(result.Recipe);
        return result.Recipe!;
    }

    static string Dump(string source) => AstPrinter.Print(ParseModule(source));

    static ScriptDiagnostic SingleDiagnostic(string source, string file = "скрипт.cubic")
    {
        ParseResult result = ScriptParser.ParseScript(file, source);
        Assert.False(result.Ok);
        return Assert.Single(result.Diagnostics);
    }

    // ------------------------------------------------------------ ru/en AST equivalence

    [Fact]
    public void RussianAndEnglishPrograms_HaveTheSameAst()
    {
        const string ru =
            "импорт \"лес/деревья\" как деревья\n" +
            "@генератор(\"пещеры\", слой=\"пещеры\", порядок=1, радиус=1, изолированно=ложь, состояние=\"чанк\")\n" +
            "функция пещеры(чанк):\n" +
            "    параметр плотность = 0.6\n" +
            "    для x в 0..31:\n" +
            "        если шум3(x, 1, 2) > плотность и не ложь:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        иначе:\n" +
            "            вернуть ничто\n" +
            "    пока истина:\n" +
            "        вернуть\n" +
            "\n" +
            "класс дом(строение):\n" +
            "    параметр высота = 3\n" +
            "    функция выполнить(себя, чанк):\n" +
            "        себя.высота = высота\n" +
            "        вернуть\n";

        const string en =
            "import \"лес/деревья\" as деревья\n" +
            "@generator(\"пещеры\", layer=\"пещеры\", order=1, radius=1, isolated=false, state=\"чанк\")\n" +
            "function пещеры(чанк):\n" +
            "    parameter плотность = 0.6\n" +
            "    for x in 0..31:\n" +
            "        if шум3(x, 1, 2) > плотность and not false:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        else:\n" +
            "            return null\n" +
            "    while true:\n" +
            "        return\n" +
            "\n" +
            "class дом(строение):\n" +
            "    parameter высота = 3\n" +
            "    function выполнить(self, чанк):\n" +
            "        self.высота = высота\n" +
            "        return\n";

        Assert.Equal(Dump(ru), Dump(en));
    }

    [Fact]
    public void MixedRussianAndEnglish_IsOneAst()
    {
        const string mixed =
            "функция test(чанк):\n" +
            "    if истина:\n" +
            "        вернуть null\n" +
            "    else:\n" +
            "        for i in 0..2:\n" +
            "            while ложь:\n" +
            "                return\n";
        string dump = AstPrinter.Print(ParseModule(mixed));
        Assert.Contains("If", dump, StringComparison.Ordinal);
        Assert.Contains("For i", dump, StringComparison.Ordinal);
        Assert.Contains("While", dump, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------ precedence

    static Expr ParseExpression(string text)
    {
        var lexer = new Lexer("expr.cubic", text);
        var parser = new Parser("expr.cubic", lexer.Tokenize());
        return parser.ParseExpr();
    }

    [Fact]
    public void Multiplication_BindsTighterThanAddition()
    {
        Expr expr = ParseExpression("1 + 2 * 3");
        var add = Assert.IsType<BinaryExpr>(expr);
        Assert.Equal(BinaryOp.Add, add.Op);
        Assert.IsType<NumberExpr>(add.Left);
        var mul = Assert.IsType<BinaryExpr>(add.Right);
        Assert.Equal(BinaryOp.Multiply, mul.Op);
    }

    [Fact]
    public void Range_HasTheLowestPrecedence()
    {
        Expr expr = ParseExpression("1 + 2..3 * 4");
        var range = Assert.IsType<RangeExpr>(expr);
        Assert.Equal(BinaryOp.Add, Assert.IsType<BinaryExpr>(range.From).Op);
        Assert.Equal(BinaryOp.Multiply, Assert.IsType<BinaryExpr>(range.To).Op);
    }

    [Fact]
    public void Logic_IsLeftAssociativeBelowComparison()
    {
        Expr expr = ParseExpression("не a и b или c");
        var or = Assert.IsType<BinaryExpr>(expr);
        Assert.Equal(BinaryOp.Or, or.Op);
        var and = Assert.IsType<BinaryExpr>(or.Left);
        Assert.Equal(BinaryOp.And, and.Op);
        Assert.IsType<UnaryExpr>(and.Left);
        Assert.IsType<NameExpr>(and.Right);
    }

    [Fact]
    public void Postfix_ChainsMemberIndexAndCall()
    {
        Expr expr = ParseExpression("чанк.блок(1, 2, 3)[0].размер");
        var member = Assert.IsType<MemberExpr>(expr);
        Assert.Equal("размер", member.Name);
        var index = Assert.IsType<IndexExpr>(member.Target);
        Assert.IsType<CallExpr>(index.Target);
    }

    // ------------------------------------------------------------ literals and arguments

    [Fact]
    public void Literals_ListsDictsAndNamedArguments()
    {
        Expr expr = ParseExpression("вызвать(1, \"два\", [3, 4], { ключ: истина, \"другой\": ничто }, имя=5)");
        var call = Assert.IsType<CallExpr>(expr);
        Assert.Equal(5, call.Args.Count);
        Assert.IsType<ListExpr>(call.Args[2].Value);
        var dict = Assert.IsType<DictExpr>(call.Args[3].Value);
        Assert.Equal(2, dict.Entries.Count);
        Assert.Equal("ключ", dict.Entries[0].Key);
        Assert.Equal("другой", dict.Entries[1].Key);
        Assert.Equal("имя", call.Args[4].Name);
    }

    [Fact]
    public void Numbers_KeepSourceText()
    {
        Assert.Equal("1.5", Assert.IsType<NumberExpr>(ParseExpression("1.5")).Text);
        Assert.Equal("31", Assert.IsType<NumberExpr>(ParseExpression("31")).Text);
    }

    // ------------------------------------------------------------ declarations

    [Fact]
    public void Class_KeepsParameterAndMethodMembers()
    {
        const string source =
            "класс дом(строение):\n" +
            "    параметр высота = 3\n" +
            "    функция выполнить(себя, чанк):\n" +
            "        вернуть\n";
        var decorated = Assert.IsType<DecoratedClass>(ParseModule(source).Declarations[0]);
        ClassDecl @class = decorated.Class;
        Assert.Equal("дом", @class.Name);
        Assert.Equal("строение", @class.BaseName);
        Assert.IsType<ParamMember>(@class.Members[0]);
        var method = Assert.IsType<MethodMember>(@class.Members[1]);
        Assert.Equal(new[] { "self", "чанк" }, method.Function.Parameters);
    }

    [Fact]
    public void Decorator_KeepsNameAndNamedArguments()
    {
        const string source =
            "@генератор(\"имя\", слой=\"с\", порядок=2)\n" +
            "функция г(чанк):\n" +
            "    вернуть\n";
        var decorated = Assert.IsType<DecoratedFunction>(ParseModule(source).Declarations[0]);
        Decorator decorator = Assert.Single(decorated.Decorators);
        Assert.Equal("имя", decorator.Name);
        Assert.Equal(new[] { "layer", "order" }, decorator.Args.Select(a => a.Name));
    }

    // ------------------------------------------------------------ recipe

    [Fact]
    public void RecipeFromSpec_Parses()
    {
        const string source =
            "# рецепт.cubic\n" +
            "режим = ручной\n" +
            "слои = [\"рельеф\", \"пещеры\", \"растительность\", \"постройки\"]\n" +
            "\n" +
            "тайга = использовать \"лес/деревья::деревья\" с { плотность: 2 }\n" +
            "тропики = использовать \"лес/деревья::деревья\" в слое \"постройки\" с { плотность: 20 }\n";

        Recipe recipe = ParseRecipe(source);
        Assert.Equal(4, recipe.Entries.Count);
        Assert.True(Assert.IsType<ModeEntry>(recipe.Entries[0]).Manual);
        var layers = Assert.IsType<LayersEntry>(recipe.Entries[1]);
        Assert.Equal(4, layers.Layers.Count);
        var instance = Assert.IsType<InstanceEntry>(recipe.Entries[2]);
        Assert.Equal("тайга", instance.Name);
        Assert.Equal("лес/деревья::деревья", instance.Generator);
        Assert.Null(instance.Layer);
        Assert.NotNull(instance.Parameters);
        var overridden = Assert.IsType<InstanceEntry>(recipe.Entries[3]);
        Assert.Equal("постройки", overridden.Layer);
        Assert.Single(overridden.Parameters!.Entries);
    }

    [Fact]
    public void Recipe_EnglishAliases()
    {
        Recipe recipe = ParseRecipe("mode = auto\nlayers = [\"a\"]\nx = use \"m::g\" in layer \"a\" with { n: 1 }\n");
        Assert.False(Assert.IsType<ModeEntry>(recipe.Entries[0]).Manual);
        Assert.Equal("a", Assert.IsType<InstanceEntry>(recipe.Entries[2]).Layer);
    }

    // ------------------------------------------------------------ errors and recovery

    [Fact]
    public void Error_InOneStatement_DoesNotHideTheNext()
    {
        const string source =
            "функция а(чанк):\n" +
            "    x = \n" +
            "    вернуть\n" +
            "функция б(чанк):\n" +
            "    вернуть\n";
        ParseResult result = ScriptParser.ParseScript("скрипт.cubic", source);
        Assert.False(result.Ok);
        Assert.Single(result.Diagnostics);
        Assert.Equal(2, result.Diagnostics[0].Line);
        Assert.NotNull(result.Module);
        Assert.Equal(2, result.Module!.Declarations.Count);
    }

    [Fact]
    public void MissingBlockIndent_IsReportedAtColon()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("функция а(чанк):\nвернуть\n");
        Assert.Equal(ScriptDiagnosticCodes.ExpectedBlock, diagnostic.Code);
        Assert.Equal(2, diagnostic.Line);
    }

    [Fact]
    public void InvalidAssignmentTarget_IsReported()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("функция а(чанк):\n    1 + 2 = 3\n");
        Assert.Equal(ScriptDiagnosticCodes.InvalidAssignmentTarget, diagnostic.Code);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(5, diagnostic.Column);
    }

    [Fact]
    public void UnexpectedIndentAtFileRoot_IsReported()
    {
        ParseResult result = ScriptParser.ParseScript("скрипт.cubic", "  x = 1\n");
        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.UnexpectedIndent);
    }

    [Fact]
    public void BadRecipeLine_IsReportedWithCoordinates()
    {
        ParseResult result = ScriptParser.ParseRecipe("рецепт.cubic", "режим = ручной\nнеправильно\n");
        Assert.False(result.Ok);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.UnexpectedToken, diagnostic.Code);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal("рецепт.cubic", diagnostic.File);
    }

    [Fact]
    public void UnterminatedString_StopsAtLexerStage()
    {
        ParseResult result = ScriptParser.ParseScript("скрипт.cubic", "x = \"abc\n");
        Assert.False(result.Ok);
        Assert.Null(result.Module);
        Assert.Equal(ScriptDiagnosticCodes.UnterminatedString, Assert.Single(result.Diagnostics).Code);
    }
}
