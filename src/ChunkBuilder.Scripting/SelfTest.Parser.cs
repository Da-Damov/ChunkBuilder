namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckParser()
    {
        // ------------------------------------------------------------ ru/en give the same AST
        const string ru =
            "@генератор(\"пещеры\", слой=\"пещеры\", порядок=1)\n" +
            "функция пещеры(чанк):\n" +
            "    параметр плотность = 0.6\n" +
            "    для x в 0..31:\n" +
            "        если шум3(x, 1, 2) > плотность и не ложь:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        иначе:\n" +
            "            вернуть ничто\n" +
            "    пока истина:\n" +
            "        вернуть\n";
        const string en =
            "@generator(\"пещеры\", layer=\"пещеры\", order=1)\n" +
            "function пещеры(чанк):\n" +
            "    parameter плотность = 0.6\n" +
            "    for x in 0..31:\n" +
            "        if шум3(x, 1, 2) > плотность and not false:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        else:\n" +
            "            return null\n" +
            "    while true:\n" +
            "        return\n";

        ParseResult ruResult = ScriptParser.ParseScript("ru.cubic", ru);
        if (!ruResult.Ok || ruResult.Module == null)
            return "cubic parser: ru-скрипт не разобран: " + FirstError(ruResult.Diagnostics);
        ParseResult enResult = ScriptParser.ParseScript("en.cubic", en);
        if (!enResult.Ok || enResult.Module == null)
            return "cubic parser: en-скрипт не разобран: " + FirstError(enResult.Diagnostics);
        if (AstPrinter.Print(ruResult.Module) != AstPrinter.Print(enResult.Module))
            return "cubic parser: ru/en дают разные AST";

        // ------------------------------------------------------------ precedence
        if (PrecedenceChain("1 + 2 * 3") != "Binary + > Number 1 > Binary * > Number 2 > Number 3")
            return "cubic parser: приоритет умножения";
        if (PrecedenceChain("1 + 2..3 * 4") != "Range > Binary + > Number 1 > Number 2 > Binary * > Number 3 > Number 4")
            return "cubic parser: приоритет диапазона";

        // ------------------------------------------------------------ recipe from spec
        const string recipeText =
            "режим = ручной\n" +
            "слои = [\"рельеф\", \"пещеры\", \"постройки\"]\n" +
            "тайга = использовать \"лес/деревья::деревья\" с { плотность: 2 }\n" +
            "тропики = использовать \"лес/деревья::деревья\" в слое \"постройки\" с { плотность: 20 }\n";
        ParseResult recipe = ScriptParser.ParseRecipe("рецепт.cubic", recipeText);
        if (!recipe.Ok || recipe.Recipe == null || recipe.Recipe.Entries.Count != 4)
            return "cubic parser: рецепт из spec.md не разобран";
        if (recipe.Recipe.Entries[0] is not ModeEntry { Manual: true }
            || recipe.Recipe.Entries[2] is not InstanceEntry { Name: "тайга", Parameters: not null }
            || recipe.Recipe.Entries[3] is not InstanceEntry { Layer: "постройки" })
            return "cubic parser: структура рецепта";

        // ------------------------------------------------------------ error recovery
        const string broken =
            "функция а(чанк):\n" +
            "    x = \n" +
            "    вернуть\n" +
            "функция б(чанк):\n" +
            "    вернуть\n";
        ParseResult brokenResult = ScriptParser.ParseScript("broken.cubic", broken);
        if (brokenResult.Ok || brokenResult.Module == null)
            return "cubic parser: битый скрипт не должен разбираться";
        if (brokenResult.Diagnostics.Count != 1 || brokenResult.Diagnostics[0].Line != 2)
            return "cubic parser: координаты ошибки";
        if (brokenResult.Module.Declarations.Count != 2)
            return "cubic parser: восстановление после ошибки";

        return "ok";
    }

    static string PrecedenceChain(string expression)
    {
        var lexer = new Lexer("expr.cubic", expression);
        var parser = new Parser("expr.cubic", lexer.Tokenize());
        if (parser.Diagnostics.Count > 0)
            return "lexer error";

        var parts = new List<string>();
        Flatten(parser.ParseExpr(), parts);
        return string.Join(" > ", parts);
    }

    static void Flatten(Expr expr, List<string> parts)
    {
        switch (expr)
        {
            case BinaryExpr binary:
                parts.Add("Binary " + (binary.Op == BinaryOp.Add ? "+" : binary.Op == BinaryOp.Multiply ? "*" : binary.Op.ToString()));
                Flatten(binary.Left, parts);
                Flatten(binary.Right, parts);
                break;
            case RangeExpr range:
                parts.Add("Range");
                Flatten(range.From, parts);
                Flatten(range.To, parts);
                break;
            case NumberExpr number:
                parts.Add("Number " + number.Text);
                break;
            default:
                parts.Add(expr.GetType().Name);
                break;
        }
    }

    static string FirstError(IReadOnlyList<ScriptDiagnostic> diagnostics)
        => diagnostics.Count == 0 ? "без диагностики" : diagnostics[0].ToString();
}
