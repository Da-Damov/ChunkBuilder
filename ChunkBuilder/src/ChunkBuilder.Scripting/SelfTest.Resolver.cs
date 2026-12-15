namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckResolver()
    {
        using TestWorld root = TestWorld.Create("cubic-resolve", seed: null);
        string Write(string relative, string text)
        {
            string path = Path.Combine(root.Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        Write("лес/деревья.cubic",
            "@генератор(\"деревья\", слой=\"растительность\", порядок=2)\n" +
            "функция деревья(чанк):\n" +
            "    параметр плотность = 2\n" +
            "    вернуть\n");
        Write("пещеры.cubic",
            "@генератор(\"пещеры\", слой=\"пещеры\", порядок=1)\n" +
            "функция пещеры(чанк):\n" +
            "    параметр плотность = 0.5\n" +
            "    вернуть\n");

        // Auto mode: one instance per generator, layers by numeric order.
        ScriptCompileResult auto = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (!auto.Ok || auto.Program == null)
            return "cubic resolver: авторежим не собрался: " + FirstError(auto.Diagnostics);
        if (auto.Program.Instances.Count != 2
            || auto.Program.Instances[0].Name != "пещеры"
            || auto.Program.Layers.Count != 2
            || auto.Program.Layers[0] != "пещеры")
            return "cubic resolver: порядок слоёв/экземпляров";
        if (auto.Program.RecipeIsManual)
            return "cubic resolver: авторежим помечен ручным";

        // Manual recipe with an override and a layer outside the list (warning, appended).
        Write("рецепт.cubic",
            "режим = ручной\n" +
            "слои = [\"постройки\"]\n" +
            "х = использовать \"лес/деревья\" с { плотность: 20 }\n" +
            "у = использовать \"лес/деревья\" в слое \"постройки\"\n");
        ScriptCompileResult manual = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (!manual.Ok || manual.Program == null)
            return "cubic resolver: ручной рецепт не собрался: " + FirstError(manual.Diagnostics);
        if (!manual.Program.RecipeIsManual)
            return "cubic resolver: ручной рецепт не помечен";
        ScriptInstance? withParams = manual.Program.Instances.FirstOrDefault(i => i.Name == "х");
        if (withParams == null
            || (long?)withParams.Parameters["плотность"] != 20L)
            return "cubic resolver: параметры экземпляра";
        if (manual.Program.Instances[0].Layer != "постройки")
            return "cubic resolver: порядок слоёв рецепта";
        if (!manual.Program.Layers.Contains("растительность"))
            return "cubic resolver: слой вне списка не добавлен";
        if (!manual.Diagnostics.Any(d => d.Code == ScriptDiagnosticCodes.LayerNotInRecipe
                                         && d.Severity == ScriptSeverity.Warning))
            return "cubic resolver: нет предупреждения о слое";

        // Unknown parameter and wrong type are errors.
        File.WriteAllText(Path.Combine(root.Root, "рецепт.cubic"),
            "х = использовать \"лес/деревья\" с { плотностьь: 1 }\n");
        ScriptCompileResult unknown = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (unknown.Ok || !unknown.Diagnostics.Any(d => d.Code == ScriptDiagnosticCodes.UnknownParameter))
            return "cubic resolver: неизвестный параметр не ошибка";

        File.WriteAllText(Path.Combine(root.Root, "рецепт.cubic"),
            "х = использовать \"лес/деревья\" с { плотность: \"много\" }\n");
        ScriptCompileResult mismatch = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (mismatch.Ok || !mismatch.Diagnostics.Any(d => d.Code == ScriptDiagnosticCodes.ParameterTypeMismatch))
            return "cubic resolver: несовпадение типа не ошибка";

        // Import cycle.
        File.Delete(Path.Combine(root.Root, "рецепт.cubic"));
        Write("цикл-а.cubic", "импорт \"цикл-б\"\n");
        Write("цикл-б.cubic", "импорт \"цикл-а\"\n");
        ScriptCompileResult cycle = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (cycle.Ok || !cycle.Diagnostics.Any(d => d.Code == ScriptDiagnosticCodes.ImportCycle))
            return "cubic resolver: цикл импорта не ошибка";

        // Import outside the root.
        Write("цикл-а.cubic", "импорт \"../вне-корня\"\n");
        File.Delete(Path.Combine(root.Root, "цикл-б.cubic"));
        ScriptCompileResult outside = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (outside.Ok || !outside.Diagnostics.Any(d => d.Code == ScriptDiagnosticCodes.ImportOutsideRoot))
            return "cubic resolver: импорт вне корня не ошибка";

        return "ok";
    }
}
