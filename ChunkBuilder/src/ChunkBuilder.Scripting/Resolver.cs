namespace ChunkBuilder.Scripting;

/// <summary>A parameter exposed to the UI parameter form.</summary>
public sealed record ParameterDescriptor(string Name, string Type, object? Default);

/// <summary>Declaration of one @generator, as seen by the UI and the runner.</summary>
public sealed class GeneratorDescriptor
{
    public string QualifiedName { get; init; } = "";
    public string Name { get; init; } = "";
    public string Layer { get; init; } = "";
    public int Order { get; init; }
    public int Radius { get; init; }
    public bool Isolated { get; init; }
    public string StateMode { get; init; } = "chunk";
    public IReadOnlyList<ParameterDescriptor> Parameters { get; init; } = Array.Empty<ParameterDescriptor>();
}

/// <summary>One named connection of a generator in the recipe.</summary>
public sealed record ScriptInstance(
    string Name,
    string Generator,
    string Layer,
    IReadOnlyDictionary<string, object?> Parameters);

/// <summary>Runtime image of one @generator: its descriptor and the declaration to execute.</summary>
public sealed class GeneratorDefinition
{
    public required GeneratorDescriptor Descriptor { get; init; }
    public string ModulePath { get; init; } = "";
    public FunctionDecl? Function { get; init; }
    public ClassDecl? Class { get; init; }
    public FunctionDecl? ExecuteMethod { get; init; }
}

/// <summary>One layer of the execution plan with its instances in execution order.</summary>
public sealed record ScriptLayer(string Name, IReadOnlyList<ScriptInstance> Instances);

/// <summary>Resolved runtime image of a compilation: modules, generators and recipe.</summary>
public sealed class ScriptUnit
{
    internal ScriptUnit()
    {
    }

    public IReadOnlyDictionary<string, Module> Modules { get; init; } =
        new Dictionary<string, Module>(StringComparer.Ordinal);

    public IReadOnlyList<GeneratorDescriptor> Generators { get; init; } = Array.Empty<GeneratorDescriptor>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptLayer> LayerPlan { get; init; } = Array.Empty<ScriptLayer>();
    public IReadOnlyDictionary<string, GeneratorDefinition> Definitions { get; init; } =
        new Dictionary<string, GeneratorDefinition>(StringComparer.Ordinal);
    public bool RecipeIsManual { get; init; }

    public ScriptProgram ToProgram() => new()
    {
        Generators = Generators,
        Instances = Instances,
        Layers = Layers,
        GlobalParameters = new Dictionary<string, object?>(StringComparer.Ordinal),
        RecipeIsManual = RecipeIsManual,
        Unit = this
    };
}

/// <summary>
/// Resolves modules, imports (sandboxed to the scripts root), the generator registry,
/// qualified names, layers, instances and parameter schemas (spec.md §5, §6, §11).
/// </summary>
public sealed class Resolver
{
    /// <summary>Layer of a generator that does not declare one.</summary>
    public const string DefaultLayer = "рельеф";

    readonly Dictionary<string, Module> modules;
    readonly Recipe? recipe;
    readonly Dictionary<string, GeneratorDefinition> definitions = new(StringComparer.Ordinal);

    public Resolver(string scriptRoot, IReadOnlyDictionary<string, Module> modules, Recipe? recipe,
        string? sharedRoot = null)
    {
        ScriptRoot = scriptRoot ?? throw new ArgumentNullException(nameof(scriptRoot));
        ArgumentNullException.ThrowIfNull(modules);
        this.modules = new Dictionary<string, Module>(modules, StringComparer.Ordinal);
        this.recipe = recipe;
        SharedRoot = sharedRoot;
    }

    public string ScriptRoot { get; }

    /// <summary>Shared read-only root (shared/ of a preset); imports may resolve there.</summary>
    public string? SharedRoot { get; }

    public Recipe? Recipe => recipe;

    public ScriptUnit Resolve(List<ScriptDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        EnsureImports(diagnostics);

        foreach (KeyValuePair<string, Module> module in modules.OrderBy(m => m.Key, StringComparer.Ordinal))
            RegisterGenerators(module.Key, module.Value, diagnostics);

        var layers = new List<string>();
        var instances = new List<ScriptInstance>();
        bool manual = false;
        ResolveInstances(layers, instances, ref manual, diagnostics);

        var orderedLayers = BuildLayerPlan(layers, instances);
        return new ScriptUnit
        {
            Modules = modules,
            Generators = definitions.Values
                .Select(d => d.Descriptor)
                .OrderBy(d => d.QualifiedName, StringComparer.Ordinal)
                .ToList(),
            Instances = orderedLayers.SelectMany(l => l.Instances).ToList(),
            Layers = orderedLayers.Select(l => l.Name).ToList(),
            LayerPlan = orderedLayers,
            Definitions = definitions,
            RecipeIsManual = manual
        };
    }

    // ---------------------------------------------------------------- imports

    void EnsureImports(List<ScriptDiagnostic> diagnostics)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 1 = on stack, 2 = done
        var stack = new List<string>();
        foreach (string id in modules.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
            VisitModule(id, state, stack, diagnostics);
    }

    void VisitModule(string id, Dictionary<string, int> state, List<string> stack, List<ScriptDiagnostic> diagnostics)
    {
        if (state.TryGetValue(id, out int known))
        {
            if (known == 2)
                return;
            return; // cycle already reported by the caller's edge
        }

        state[id] = 1;
        stack.Add(id);
        Module module = modules[id];
        foreach (ImportStmt import in module.Imports)
        {
            string? target = ResolveImport(import, diagnostics);
            if (target == null)
                continue;

            if (state.TryGetValue(target, out int targetState) && targetState == 1)
            {
                int start = stack.IndexOf(target);
                string chain = string.Join(" → ", stack.Skip(start < 0 ? 0 : start).Append(target));
                Add(diagnostics, import.Span, ScriptDiagnosticCodes.ImportCycle,
                    "Циклический импорт: " + chain + ".");
                continue;
            }

            VisitModule(target, state, stack, diagnostics);
        }

        stack.RemoveAt(stack.Count - 1);
        state[id] = 2;
    }

    string? ResolveImport(ImportStmt import, List<ScriptDiagnostic> diagnostics)
    {
        string root;
        try
        {
            root = Path.GetFullPath(ScriptRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Add(diagnostics, import.Span, ScriptDiagnosticCodes.ImportOutsideRoot,
                "Не удалось разобрать путь импорта: " + ex.Message);
            return null;
        }

        string requested = import.Path.Replace('\\', '/');
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, requested));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Add(diagnostics, import.Span, ScriptDiagnosticCodes.ImportOutsideRoot,
                "Небезопасный путь импорта: " + import.Path + ".");
            return null;
        }

        if (!IsInside(root, full))
        {
            if (SharedRoot == null || !TryResolveWithRoot(SharedRoot, requested, out full, out string sharedError))
            {
                Add(diagnostics, import.Span, ScriptDiagnosticCodes.ImportOutsideRoot,
                    "Импорт за пределы корня скриптов запрещён: " + import.Path + ".");
                return null;
            }
        }

        string file = full;
        if (!File.Exists(file) && !file.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            file += ".cubic";
        if (!File.Exists(file))
        {
            Add(diagnostics, import.Span, ScriptDiagnosticCodes.ImportNotFound,
                "Модуль не найден: " + import.Path + ".");
            return null;
        }

        string idRoot = IsInside(root, full) ? root : SharedRoot!;
        string id = ScriptCompiler.ModulePath(idRoot, file);
        if (modules.ContainsKey(id))
            return id;

        string source;
        try
        {
            source = File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Add(diagnostics, import.Span, ScriptDiagnosticCodes.ScriptReadFailed,
                "Не удалось прочитать модуль: " + ex.Message);
            return null;
        }

        ParseResult parsed = ScriptParser.ParseScript(file, source);
        if (!parsed.Ok || parsed.Module == null)
        {
            diagnostics.AddRange(parsed.Diagnostics);
            return null;
        }

        modules[id] = parsed.Module;
        return id;
    }

    bool TryResolveWithRoot(string root, string requested, out string full, out string error)
    {
        error = "";
        string relative = requested;
        if (relative.StartsWith("shared/", StringComparison.Ordinal))
            relative = relative["shared/".Length..];
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(root, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Небезопасный путь импорта: " + requested + ".";
            full = "";
            return false;
        }

        if (!IsInside(root, candidate))
        {
            error = "Импорт за пределы корня запрещён: " + requested + ".";
            full = "";
            return false;
        }

        full = candidate;
        return true;
    }

    static bool IsInside(string root, string path)
    {
        string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(path, normalizedRoot, StringComparison.Ordinal))
            return true;
        return path.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || path.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- generator registry

    void RegisterGenerators(string modulePath, Module module, List<ScriptDiagnostic> diagnostics)
    {
        var seen = new Dictionary<string, SourceSpan>(StringComparer.Ordinal);
        foreach (Decl declaration in module.Declarations)
        {
            IReadOnlyList<Decorator> decorators;
            FunctionDecl? function = null;
            ClassDecl? @class = null;
            SourceSpan span;
            switch (declaration)
            {
                case DecoratedFunction decorated:
                    decorators = decorated.Decorators;
                    function = decorated.Function;
                    span = decorated.Span;
                    break;
                case DecoratedClass decoratedClass:
                    decorators = decoratedClass.Decorators;
                    @class = decoratedClass.Class;
                    span = decoratedClass.Span;
                    break;
                default:
                    continue;
            }

            if (decorators.Count == 0)
                continue;
            if (decorators.Count > 1)
            {
                Add(diagnostics, span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                    "У объявления может быть только один @генератор.");
                continue;
            }

            Decorator decorator = decorators[0];
            if (seen.TryGetValue(decorator.Name, out SourceSpan first))
            {
                Add(diagnostics, decorator.Span, ScriptDiagnosticCodes.DuplicateGenerator,
                    "Генератор «" + decorator.Name + "» уже объявлен в модуле (строка "
                    + first.Line.ToString(System.Globalization.CultureInfo.InvariantCulture) + ").");
                continue;
            }

            seen[decorator.Name] = decorator.Span;
            GeneratorDefinition? definition = BuildDefinition(modulePath, decorator, function, @class, diagnostics);
            if (definition != null)
                definitions[definition.Descriptor.QualifiedName] = definition;
        }
    }

    GeneratorDefinition? BuildDefinition(string modulePath, Decorator decorator,
        FunctionDecl? function, ClassDecl? @class, List<ScriptDiagnostic> diagnostics)
    {
        string layer = DefaultLayer;
        int order = 0;
        int radius = 0;
        bool isolated = false;
        string state = "chunk";
        bool valid = true;

        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (DecoratorArg arg in decorator.Args)
        {
            if (!known.Add(arg.Name))
            {
                Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                    "Аргумент декоратора «" + arg.Name + "» повторяется.");
                valid = false;
                continue;
            }

            if (!Literals.TryGet(arg.Value, out object? value))
            {
                Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                    "Аргумент декоратора «" + arg.Name + "» должен быть литералом.");
                valid = false;
                continue;
            }

            switch (arg.Name)
            {
                case "layer":
                    if (value is string layerName && layerName.Length > 0)
                        layer = layerName;
                    else
                    {
                        Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                            "layer/слой должен быть непустой строкой.");
                        valid = false;
                    }

                    break;
                case "order":
                    if (value is long orderValue && orderValue is >= int.MinValue and <= int.MaxValue)
                        order = (int)orderValue;
                    else
                    {
                        Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                            "order/порядок должен быть целым числом.");
                        valid = false;
                    }

                    break;
                case "radius":
                    if (value is long radiusValue && radiusValue is >= 0 and <= 1024)
                        radius = (int)radiusValue;
                    else
                    {
                        Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                            "radius/радиус должен быть целым числом 0..1024.");
                        valid = false;
                    }

                    break;
                case "isolated":
                    if (value is bool isolatedValue)
                        isolated = isolatedValue;
                    else
                    {
                        Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                            "isolated/изолированно должен быть булевым значением.");
                        valid = false;
                    }

                    break;
                case "state":
                    if (value is string stateValue && stateValue is "chunk" or "run")
                        state = stateValue;
                    else
                    {
                        Add(diagnostics, arg.Span, ScriptDiagnosticCodes.InvalidDecoratorArgument,
                            "state/состояние должен быть \"чанк\"/\"chunk\" или \"прогон\"/\"run\".");
                        valid = false;
                    }

                    break;
                default:
                    Add(diagnostics, arg.Span, ScriptDiagnosticCodes.UnknownDecoratorArgument,
                        "Неизвестный аргумент декоратора: " + arg.Name
                        + ". Допустимы layer, order, radius, isolated, state.");
                    valid = false;
                    break;
            }
        }

        FunctionDecl? executeMethod = null;
        var parameters = new List<ParameterDescriptor>();
        if (function != null)
        {
            if (function.Parameters.Count != 1)
            {
                Add(diagnostics, function.Span, ScriptDiagnosticCodes.InvalidGeneratorSignature,
                    "Функция-генератор «" + function.Name + "» должна принимать ровно один параметр-чанк.");
                valid = false;
            }

            CollectParameters(function.Body.OfType<ParamStmt>(), modulePath, parameters, diagnostics);
        }
        else if (@class != null)
        {
            executeMethod = @class.Members
                .OfType<MethodMember>()
                .Select(m => m.Function)
                .FirstOrDefault(f => f.Name is "выполнить" or "execute");
            if (executeMethod == null)
            {
                Add(diagnostics, @class.Span, ScriptDiagnosticCodes.InvalidGeneratorSignature,
                    "Класс-генератор «" + @class.Name + "» должен иметь метод выполнить(себя, чанк).");
                valid = false;
            }
            else if (executeMethod.Parameters.Count != 2 || executeMethod.Parameters[0] != "self")
            {
                Add(diagnostics, executeMethod.Span, ScriptDiagnosticCodes.InvalidGeneratorSignature,
                    "Метод выполнить должен принимать (себя, чанк).");
                valid = false;
            }

            CollectParameters(
                @class.Members.OfType<ParamMember>().Select(p => new ParamStmt(p.Span, p.Name, p.Default)),
                modulePath, parameters, diagnostics);
        }

        if (!valid)
            return null;

        string qualified = modulePath + "::" + decorator.Name;
        return new GeneratorDefinition
        {
            Descriptor = new GeneratorDescriptor
            {
                QualifiedName = qualified,
                Name = decorator.Name,
                Layer = layer,
                Order = order,
                Radius = radius,
                Isolated = isolated,
                StateMode = state,
                Parameters = parameters
            },
            ModulePath = modulePath,
            Function = function,
            Class = @class,
            ExecuteMethod = executeMethod
        };
    }

    void CollectParameters(IEnumerable<ParamStmt> parameters, string modulePath,
        List<ParameterDescriptor> schema, List<ScriptDiagnostic> diagnostics)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ParamStmt parameter in parameters)
        {
            if (!seen.Add(parameter.Name))
            {
                Add(diagnostics, parameter.Span, ScriptDiagnosticCodes.DuplicateParameter,
                    "Параметр «" + parameter.Name + "» объявлен дважды.");
                continue;
            }

            if (!Literals.TryGet(parameter.Default, out object? value))
            {
                Add(diagnostics, parameter.Span, ScriptDiagnosticCodes.InvalidParameterDefault,
                    "Значение по умолчанию параметра «" + parameter.Name + "» должно быть литералом.");
                continue;
            }

            schema.Add(new ParameterDescriptor(parameter.Name, Literals.TypeName(value), value));
        }
    }

    // ---------------------------------------------------------------- instances and layers

    void ResolveInstances(List<string> layers, List<ScriptInstance> instances, ref bool manual,
        List<ScriptDiagnostic> diagnostics)
    {
        var recipeInstances = new List<InstanceEntry>();
        var recipeLayers = new List<string>();
        var layerSpans = new Dictionary<string, SourceSpan>(StringComparer.Ordinal);
        bool hasLayersEntry = false;

        if (recipe != null)
        {
            foreach (RecipeEntry entry in recipe.Entries)
            {
                switch (entry)
                {
                    case ModeEntry mode:
                        manual = mode.Manual;
                        break;
                    case LayersEntry layersEntry:
                        hasLayersEntry = true;
                        foreach (Expr layerExpr in layersEntry.Layers)
                        {
                            if (!Literals.TryGet(layerExpr, out object? value) || value is not string layerName)
                            {
                                Add(diagnostics, layerExpr.Span, ScriptDiagnosticCodes.InvalidLayer,
                                    "Слой должен быть строковым литералом.");
                                continue;
                            }

                            if (recipeLayers.Contains(layerName))
                            {
                                Add(diagnostics, layerExpr.Span, ScriptDiagnosticCodes.InvalidLayer,
                                    "Слой «" + layerName + "» уже указан в списке.");
                                continue;
                            }

                            recipeLayers.Add(layerName);
                        }

                        break;
                    case InstanceEntry instance:
                        recipeInstances.Add(instance);
                        break;
                }
            }
        }

        if (recipeInstances.Count == 0)
        {
            AddAutoInstances(instances);
        }
        else
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (InstanceEntry entry in recipeInstances)
            {
                if (!names.Add(entry.Name))
                {
                    Add(diagnostics, entry.Span, ScriptDiagnosticCodes.DuplicateInstance,
                        "Экземпляр «" + entry.Name + "» объявлен дважды.");
                    continue;
                }

                GeneratorDefinition? definition = ResolveGenerator(entry.Generator, entry.Span, diagnostics);
                if (definition == null)
                    continue;

                var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (ParameterDescriptor descriptor in definition.Descriptor.Parameters)
                    parameters[descriptor.Name] = Literals.Clone(descriptor.Default);

                if (entry.Parameters != null)
                {
                    foreach (DictEntry overrideEntry in entry.Parameters.Entries)
                    {
                        ParameterDescriptor? schema = definition.Descriptor.Parameters
                            .FirstOrDefault(p => p.Name == overrideEntry.Key);
                        if (schema == null)
                        {
                            Add(diagnostics, overrideEntry.Span, ScriptDiagnosticCodes.UnknownParameter,
                                "У генератора «" + definition.Descriptor.QualifiedName + "» нет параметра «"
                                + overrideEntry.Key + "»" + Suggest(overrideEntry.Key,
                                    definition.Descriptor.Parameters.Select(p => p.Name)) + ".");
                            continue;
                        }

                        if (!Literals.TryGet(overrideEntry.Value, out object? value))
                        {
                            Add(diagnostics, overrideEntry.Span, ScriptDiagnosticCodes.InvalidRecipe,
                                "Значение параметра «" + overrideEntry.Key + "» должно быть литералом.");
                            continue;
                        }

                        if (!Literals.MatchesType(schema.Type, value))
                        {
                            Add(diagnostics, overrideEntry.Span, ScriptDiagnosticCodes.ParameterTypeMismatch,
                                "Параметр «" + overrideEntry.Key + "» ожидает " + schema.Type + ", получено "
                                + Literals.TypeName(value) + ".");
                            continue;
                        }

                        parameters[overrideEntry.Key] = Literals.Clone(value);
                    }
                }

                instances.Add(new ScriptInstance(entry.Name, definition.Descriptor.QualifiedName,
                    entry.Layer ?? definition.Descriptor.Layer, parameters));
                string instanceLayer = entry.Layer ?? definition.Descriptor.Layer;
                if (!layerSpans.ContainsKey(instanceLayer))
                    layerSpans[instanceLayer] = entry.Span;
            }
        }

        // Layer order: recipe list, otherwise numeric order, otherwise first mention.
        var ordered = new List<string>();
        foreach (string layer in recipeLayers)
            ordered.Add(layer);

        foreach (string layer in instances
                     .Select((instance, index) => (instance, index))
                     .GroupBy(pair => pair.instance.Layer)
                     .OrderBy(group => MinOrder(group.Select(pair => pair.instance)))
                     .ThenBy(group => group.Min(pair => pair.index))
                     .Select(group => group.Key))
        {
            if (ordered.Contains(layer))
                continue;
            if (hasLayersEntry)
            {
                SourceSpan at = layerSpans.TryGetValue(layer, out SourceSpan span) ? span : SourceSpan.At(1, 1);
                Add(diagnostics, at, ScriptDiagnosticCodes.LayerNotInRecipe,
                    "Слой «" + layer + "» отсутствует в слои = [...] — добавлен в конец.",
                    ScriptSeverity.Warning);
            }

            ordered.Add(layer);
        }

        layers.AddRange(ordered);
    }

    int MinOrder(IEnumerable<ScriptInstance> instances)
    {
        int min = int.MaxValue;
        foreach (ScriptInstance instance in instances)
        {
            if (definitions.TryGetValue(instance.Generator, out GeneratorDefinition? definition))
                min = Math.Min(min, definition.Descriptor.Order);
        }

        return min == int.MaxValue ? 0 : min;
    }

    void AddAutoInstances(List<ScriptInstance> instances)
    {
        // A short name is used only when it is unique: otherwise the instance name would
        // depend on which duplicate happened to be registered first and the RNG stream
        // would change when another module is added.
        var shortCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (GeneratorDefinition definition in definitions.Values)
        {
            shortCounts.TryGetValue(definition.Descriptor.Name, out int count);
            shortCounts[definition.Descriptor.Name] = count + 1;
        }

        foreach (GeneratorDefinition definition in definitions.Values
                     .OrderBy(d => d.Descriptor.Order)
                     .ThenBy(d => d.Descriptor.QualifiedName, StringComparer.Ordinal))
        {
            string name = shortCounts[definition.Descriptor.Name] > 1
                ? definition.Descriptor.QualifiedName
                : definition.Descriptor.Name;

            var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (ParameterDescriptor descriptor in definition.Descriptor.Parameters)
                parameters[descriptor.Name] = Literals.Clone(descriptor.Default);

            instances.Add(new ScriptInstance(name, definition.Descriptor.QualifiedName,
                definition.Descriptor.Layer, parameters));
        }
    }

    GeneratorDefinition? ResolveGenerator(string name, SourceSpan span, List<ScriptDiagnostic> diagnostics)
    {
        if (definitions.TryGetValue(name, out GeneratorDefinition? exact))
            return exact;

        IEnumerable<GeneratorDefinition> matches;
        if (name.Contains("::", StringComparison.Ordinal))
        {
            matches = definitions.Values.Where(d =>
                string.Equals(d.Descriptor.QualifiedName, name, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            matches = definitions.Values.Where(d =>
                string.Equals(d.Descriptor.Name, name, StringComparison.OrdinalIgnoreCase));
            if (!matches.Any())
            {
                // A module path with a single generator may omit "::имя".
                List<GeneratorDefinition> byModule = definitions.Values
                    .Where(d => string.Equals(d.ModulePath, name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (byModule.Count == 1)
                    return byModule[0];
                matches = byModule;
            }
        }

        List<GeneratorDefinition> found = matches.ToList();
        if (found.Count == 1)
            return found[0];
        if (found.Count > 1)
        {
            Add(diagnostics, span, ScriptDiagnosticCodes.UnknownGenerator,
                "Генератор «" + name + "» неоднозначен: "
                + string.Join(", ", found.Select(d => d.Descriptor.QualifiedName)) + ".");
            return null;
        }

        Add(diagnostics, span, ScriptDiagnosticCodes.UnknownGenerator,
            "Генератор не найден: " + name + Suggest(name, definitions.Values.SelectMany(d =>
                new[] { d.Descriptor.Name, d.Descriptor.QualifiedName })) + ".");
        return null;
    }

    IReadOnlyList<ScriptLayer> BuildLayerPlan(List<string> layers, List<ScriptInstance> instances)
    {
        var result = new List<ScriptLayer>();
        foreach (string layer in layers)
        {
            List<ScriptInstance> inLayer = instances
                .Where(i => i.Layer == layer)
                .Select((instance, index) => (instance, index))
                .OrderBy(pair => definitions.TryGetValue(pair.instance.Generator, out GeneratorDefinition? d)
                    ? d.Descriptor.Order
                    : 0)
                .ThenBy(pair => pair.index)
                .Select(pair => pair.instance)
                .ToList();
            result.Add(new ScriptLayer(layer, inLayer));
        }

        return result;
    }

    // ---------------------------------------------------------------- helpers

    void Add(List<ScriptDiagnostic> diagnostics, SourceSpan span, string code, string message,
        ScriptSeverity severity = ScriptSeverity.Error)
    {
        diagnostics.Add(new ScriptDiagnostic(ScriptRoot, span.Line, span.Column, code, severity, message));
    }

    internal static string Suggest(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string candidate in candidates)
        {
            int distance = Distance(name.ToLowerInvariant(), candidate.ToLowerInvariant());
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        if (best == null || bestDistance > Math.Max(2, name.Length / 3))
            return "";
        return ", возможно: " + best;
    }

    static int Distance(string a, string b)
    {
        if (a.Length == 0)
            return b.Length;
        if (b.Length == 0)
            return a.Length;
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
