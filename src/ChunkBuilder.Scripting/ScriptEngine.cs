namespace ChunkBuilder.Scripting;

/// <summary>Progress of one script run (host-api.md §4).</summary>
public sealed record ScriptProgress(int TotalChunks, int DoneChunks, string CurrentLayer, string CurrentInstance);

/// <summary>Inputs of the chunk execution engine.</summary>
public sealed class ScriptEngineOptions
{
    public required ScriptUnit Unit { get; init; }
    public int Seed { get; init; }
    public int TotalChunks { get; init; }
    public int DefaultLight { get; init; } = 1;
    public Action<string>? Print { get; init; }
    public Func<string, object?>? CreateBuild { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
}

/// <summary>
/// Runs the resolved layer/instance plan for one chunk at a time (spec.md §6).
/// Instance state ("чанк" vs "прогон"), isolation overlays and per-instance RNG live here;
/// blocks go through <see cref="ChunkHost"/> into <see cref="ChunkStore"/>.
/// </summary>
public sealed class ScriptEngine
{
    readonly ScriptEngineOptions options;
    readonly Interpreter interpreter;
    readonly EngineContext context;
    readonly Dictionary<string, InstanceState> states = new(StringComparer.Ordinal);
    int doneChunks;
    string currentLayer = "";
    string currentInstance = "";

    public ScriptEngine(ScriptEngineOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.Unit == null)
            throw new ArgumentException("Unit обязателен.", nameof(options));
        context = new EngineContext(this);
        interpreter = new Interpreter(options.Unit, context);
        MaxRadius = options.Unit.Definitions.Values
            .Select(d => d.Descriptor.Radius)
            .DefaultIfEmpty(0)
            .Max();
    }

    public ScriptUnit Unit => options.Unit;

    public Interpreter Interpreter => interpreter;

    public int MaxRadius { get; }

    /// <summary>Executes every layer and instance for one chunk; returns its buffer if anything exists.</summary>
    public ChunkBuffer? ExecuteChunk(int cx, int cy, int cz, ChunkStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        foreach (ScriptLayer layer in options.Unit.LayerPlan)
        {
            currentLayer = layer.Name;
            foreach (ScriptInstance instance in layer.Instances)
            {
                currentInstance = instance.Name;
                options.CancellationToken.ThrowIfCancellationRequested();
                GeneratorDefinition definition = options.Unit.Definitions[instance.Generator];
                RunInstance(instance, definition, cx, cy, cz, store);
            }
        }

        // Isolated writes are a per-chunk overlay for state=chunk generators; keeping them
        // between chunks would leak blocks from one chunk into the next (P7b).
        foreach (InstanceState state in states.Values)
        {
            if (state.StateMode != "run")
                state.IsolatedWrites.Clear();
        }

        doneChunks++;
        options.Progress?.Report(new ScriptProgress(options.TotalChunks, doneChunks, currentLayer, currentInstance));
        return store.Get(cx, cy, cz);
    }

    void RunInstance(ScriptInstance instance, GeneratorDefinition definition, int cx, int cy, int cz,
        ChunkStore store)
    {
        if (!states.TryGetValue(instance.Name, out InstanceState? state))
        {
            state = new InstanceState { StateMode = definition.Descriptor.StateMode };
            states[instance.Name] = state;
        }

        var window = new ChunkWindow(cx, cy, cz, definition.Descriptor.Radius);
        var random = new XorShift64(ScriptNoise.SeedFor(options.Seed, instance.Name, cx, cy, cz));
        var host = new ChunkHost(store, window, options.DefaultLight,
            random.Range,
            definition.Descriptor.Isolated ? state.IsolatedWrites : null);
        context.Random = random;

        ScriptEnvironment module = interpreter.ModuleEnvironment(definition.ModulePath)
            ?? throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, definition.ModulePath,
                SourceSpan.At(1, 1), "Модуль генератора не загружен: " + definition.ModulePath + ".");

        bool persistent = definition.Descriptor.StateMode == "run";
        if (definition.Function is { } function)
        {
            ScriptEnvironment environment;
            if (persistent)
            {
                // Parameters are inputs of the run: bind them once, otherwise a parameter
                // sharing a name with a state variable would reset it every chunk.
                if (state.Environment == null)
                {
                    state.Environment = module.Child();
                    foreach (KeyValuePair<string, object?> parameter in instance.Parameters)
                        state.Environment.Define(parameter.Key, CubicValue.FromNative(parameter.Value));
                }

                environment = state.Environment;
            }
            else
            {
                environment = module.Child();
                foreach (KeyValuePair<string, object?> parameter in instance.Parameters)
                    environment.Define(parameter.Key, CubicValue.FromNative(parameter.Value));
            }

            environment.Define(function.Parameters[0], host);
            interpreter.RunFunctionBody(function, environment, definition.ModulePath);
            return;
        }

        if (definition.Class is { } @class && definition.ExecuteMethod is { } execute)
        {
            ClassValue? classValue = interpreter.FindClass(definition.ModulePath, @class.Name);
            if (classValue == null)
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, definition.ModulePath,
                    @class.Span, "Класс генератора не загружен: " + @class.Name + ".");

            InstanceValue target;
            if (persistent)
            {
                if (state.Instance == null)
                {
                    state.Instance = Instantiate(classValue, instance);
                }

                target = state.Instance;
            }
            else
            {
                target = Instantiate(classValue, instance);
            }

            var method = new BoundMethodValue(new FunctionValue
            {
                Declaration = execute,
                Closure = classValue.Closure,
                Module = definition.ModulePath
            }, target);
            interpreter.InvokeValue(method, new object?[] { host }, null, execute.Span);
            return;
        }

        throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, definition.ModulePath,
            SourceSpan.At(1, 1), "Генератор «" + definition.Descriptor.QualifiedName + "» не имеет тела.");
    }

    InstanceValue Instantiate(ClassValue @class, ScriptInstance instance)
    {
        var named = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object?> parameter in instance.Parameters)
            named[parameter.Key] = CubicValue.FromNative(parameter.Value);
        return interpreter.Instantiate(@class, Array.Empty<object?>(), named);
    }

    sealed class InstanceState
    {
        public string StateMode = "chunk";
        public ScriptEnvironment? Environment;
        public InstanceValue? Instance;
        public Dictionary<(int Cx, int Cy, int Cz, int Index), (ushort Id, byte Data)> IsolatedWrites = new();
    }

    sealed class EngineContext : InterpreterContext
    {
        readonly ScriptEngine engine;

        public EngineContext(ScriptEngine engine)
        {
            this.engine = engine;
        }

        public XorShift64? Random { get; set; }

        public override void Print(string text) => engine.options.Print?.Invoke(text);

        public override void CheckCancellation() =>
            engine.options.CancellationToken.ThrowIfCancellationRequested();

        public override long NextRandom(long from, long to)
        {
            if (Random == null)
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "",
                    SourceSpan.At(1, 1), "Случайность недоступна в этом контексте.");
            return Random.Range(from, to);
        }

        public override double Noise(int dimensions, double x, double y, double z) => dimensions switch
        {
            1 => ScriptNoise.Noise(engine.options.Seed, x),
            2 => ScriptNoise.Noise2(engine.options.Seed, x, y),
            _ => ScriptNoise.Noise3(engine.options.Seed, x, y, z)
        };

        public override long Hash(long x, long y, long z) => ScriptNoise.Hash(x, y, z);

        public override object? CreateBuild(string path) =>
            engine.options.CreateBuild != null
                ? engine.options.CreateBuild(path)
                : throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "",
                    SourceSpan.At(1, 1), "Постройки недоступны в этом контексте.");
    }
}
