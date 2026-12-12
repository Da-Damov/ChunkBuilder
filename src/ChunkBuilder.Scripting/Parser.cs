using System.Globalization;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Recursive-descent parser of cubic scripts and recipes (spec.md §3, §11).
/// On an error it records a diagnostic and recovers to the end of the line, so one
/// broken statement does not hide the rest of the file.
/// </summary>
public sealed class Parser
{
    readonly IReadOnlyList<Token> tokens;
    readonly List<ScriptDiagnostic> diagnostics = new();
    int index;

    public Parser(string file, IReadOnlyList<Token> tokens)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
        this.tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
    }

    public Parser(IReadOnlyList<Token> tokens) : this("", tokens)
    {
    }

    public string File { get; }

    public IReadOnlyList<Token> Tokens => tokens;

    public IReadOnlyList<ScriptDiagnostic> Diagnostics => diagnostics;

    // ---------------------------------------------------------------- modules

    /// <summary>Parses a .cubic module: imports and decorated declarations.</summary>
    public Module ParseModule()
    {
        var imports = new List<ImportStmt>();
        var declarations = new List<Decl>();
        SourceSpan start = Current.Span;

        while (!Check(TokenKind.Eof))
        {
            if (Match(TokenKind.Newline))
                continue;

            if (Check(TokenKind.Indent))
            {
                Error(Current.Span, ScriptDiagnosticCodes.UnexpectedIndent, "Неожиданный отступ в начале файла.");
                SkipStrayBlock();
                continue;
            }

            if (Check(TokenKind.Dedent))
            {
                Advance();
                continue;
            }

            try
            {
                if (Check(TokenKind.Import))
                {
                    imports.Add(ParseImport());
                    continue;
                }

                if (Check(TokenKind.At) || Check(TokenKind.Function) || Check(TokenKind.Class))
                {
                    declarations.Add(ParseDeclaration());
                    continue;
                }

                Error(Current.Span, ScriptDiagnosticCodes.ExpectedDeclaration,
                    "Ожидалось объявление (функция, класс) или импорт, найдено: " + Describe(Current) + ".");
                SynchronizeLine();
            }
            catch (ParseRecovery)
            {
                SynchronizeLine();
            }
        }

        return new Module(start, imports, declarations);
    }

    ImportStmt ParseImport()
    {
        Token keyword = Advance(); // импорт / import
        Token path = Require(TokenKind.String, "После импорта нужна строка с путём.");
        string? alias = null;
        if (Match(TokenKind.As))
            alias = RequireName("После «как» нужно имя модуля.");
        ExpectNewline();
        return new ImportStmt(keyword.Span, path.Text, alias);
    }

    Decl ParseDeclaration()
    {
        var decorators = new List<Decorator>();
        SourceSpan start = Current.Span;
        while (Check(TokenKind.At))
            decorators.Add(ParseDecorator());

        if (Check(TokenKind.Function))
        {
            FunctionDecl function = ParseFunction();
            return new DecoratedFunction(start, decorators, function);
        }

        if (Check(TokenKind.Class))
        {
            ClassDecl @class = ParseClass();
            return new DecoratedClass(start, decorators, @class);
        }

        Error(Current.Span, ScriptDiagnosticCodes.ExpectedDeclaration,
            "После декоратора ожидалась функция или класс.");
        throw new ParseRecovery();
    }

    Decorator ParseDecorator()
    {
        Token at = Advance(); // @
        if (!Check(TokenKind.Generator))
        {
            Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken,
                "Неизвестный декоратор: @" + Describe(Current) + ". Поддерживается только @генератор/@generator.");
            throw new ParseRecovery();
        }

        Advance();
        Require(TokenKind.LParen, "После @генератор нужна скобка «(».");
        Token name = Require(TokenKind.String, "Первым аргументом @генератор должна быть строка с именем.");
        var args = new List<DecoratorArg>();
        while (Match(TokenKind.Comma))
        {
            Token argName = Require(TokenKind.Identifier, "Ожидалось имя аргумента декоратора.");
            Require(TokenKind.Assign, "После имени аргумента декоратора нужен «=».");
            Expr value = ParseExpr();
            string canonical = CanonicalDecoratorArg(argName.Text);
            if (canonical == "state" && value is StringExpr state)
            {
                string? mapped = state.Value switch
                {
                    "чанк" => "chunk",
                    "прогон" => "run",
                    _ => null
                };
                if (mapped != null)
                    value = new StringExpr(state.Span, mapped);
            }

            args.Add(new DecoratorArg(argName.Span, canonical, value));
        }

        Require(TokenKind.RParen, "Закрывающая скобка декоратора.");
        ExpectNewline();
        return new Decorator(at.Span, name.Text, args);
    }

    FunctionDecl ParseFunction()
    {
        Token keyword = Advance(); // функция / function
        Token name = Require(TokenKind.Identifier, "Ожидалось имя функции.");
        Require(TokenKind.LParen, "После имени функции нужна скобка «(».");
        var parameters = new List<string>();
        if (!Check(TokenKind.RParen))
        {
            parameters.Add(RequireParameterName());
            while (Match(TokenKind.Comma))
                parameters.Add(RequireParameterName());
        }

        Require(TokenKind.RParen, "Закрывающая скобка списка параметров.");
        Require(TokenKind.Colon, "После параметров функции нужен «:».");
        IReadOnlyList<Stmt> body = ParseSuite();
        return new FunctionDecl(keyword.Span, name.Text, parameters, body);
    }

    string RequireParameterName()
    {
        if (Check(TokenKind.Identifier))
            return Advance().Text;
        if (Check(TokenKind.Self))
        {
            Advance();
            return "self";
        }

        Error(Current.Span, ScriptDiagnosticCodes.ExpectedName, "Ожидалось имя параметра.");
        throw new ParseRecovery();
    }

    ClassDecl ParseClass()
    {
        Token keyword = Advance(); // класс / class
        Token name = Require(TokenKind.Identifier, "Ожидалось имя класса.");
        string? baseName = null;
        if (Match(TokenKind.LParen))
        {
            baseName = Require(TokenKind.Identifier, "Ожидалось имя базового класса.").Text;
            Require(TokenKind.RParen, "Закрывающая скобка базового класса.");
        }

        Require(TokenKind.Colon, "После объявления класса нужен «:».");
        if (!Match(TokenKind.Newline))
        {
            Error(Current.Span, ScriptDiagnosticCodes.ExpectedBlock, "После «:» класса нужен перевод строки.");
            throw new ParseRecovery();
        }

        if (!Match(TokenKind.Indent))
        {
            Error(Current.Span, ScriptDiagnosticCodes.ExpectedBlock, "Тело класса должно быть с отступом.");
            throw new ParseRecovery();
        }

        var members = new List<ClassMember>();
        while (!Check(TokenKind.Dedent) && !Check(TokenKind.Eof))
        {
            if (Match(TokenKind.Newline))
                continue;

            try
            {
                if (Check(TokenKind.Parameter))
                {
                    ParamStmt parameter = ParseParamStmt();
                    members.Add(new ParamMember(parameter.Span, parameter.Name, parameter.Default));
                    continue;
                }

                if (Check(TokenKind.Function))
                {
                    members.Add(new MethodMember(Current.Span, ParseFunction()));
                    continue;
                }

                Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken,
                    "В классе ожидался параметр или функция, найдено: " + Describe(Current) + ".");
                SynchronizeLine();
            }
            catch (ParseRecovery)
            {
                SynchronizeLine();
            }
        }

        Match(TokenKind.Dedent);
        return new ClassDecl(keyword.Span, name.Text, baseName, members);
    }

    // ---------------------------------------------------------------- statements

    IReadOnlyList<Stmt> ParseSuite()
    {
        if (!Match(TokenKind.Newline))
        {
            Error(Current.Span, ScriptDiagnosticCodes.ExpectedBlock, "После «:» нужен перевод строки.");
            throw new ParseRecovery();
        }

        if (!Match(TokenKind.Indent))
        {
            Error(Current.Span, ScriptDiagnosticCodes.ExpectedBlock, "Ожидался блок с отступом.");
            throw new ParseRecovery();
        }

        var statements = new List<Stmt>();
        while (!Check(TokenKind.Dedent) && !Check(TokenKind.Eof))
        {
            if (Match(TokenKind.Newline))
                continue;

            try
            {
                Stmt? statement = ParseStmt();
                if (statement != null)
                    statements.Add(statement);
            }
            catch (ParseRecovery)
            {
                SynchronizeLine();
            }
        }

        Match(TokenKind.Dedent);
        return statements;
    }

    Stmt? ParseStmt()
    {
        if (Check(TokenKind.Parameter))
            return ParseParamStmt();
        if (Check(TokenKind.If))
            return ParseIf();
        if (Check(TokenKind.For))
            return ParseFor();
        if (Check(TokenKind.While))
            return ParseWhile();
        if (Check(TokenKind.Return))
            return ParseReturn();
        if (Check(TokenKind.At) || Check(TokenKind.Function) || Check(TokenKind.Class))
        {
            Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken,
                "Объявление не может стоять внутри блока.");
            throw new ParseRecovery();
        }

        return ParseAssignOrExpr();
    }

    ParamStmt ParseParamStmt()
    {
        Token keyword = Advance(); // параметр / parameter
        Token name = Require(TokenKind.Identifier, "Ожидалось имя параметра.");
        Require(TokenKind.Assign, "После имени параметра нужен «=».");
        Expr value = ParseExpr();
        ExpectNewline();
        return new ParamStmt(keyword.Span, name.Text, value);
    }

    IfStmt ParseIf()
    {
        Token keyword = Advance();
        Expr condition = ParseExpr();
        Require(TokenKind.Colon, "После условия нужен «:».");
        IReadOnlyList<Stmt> then = ParseSuite();
        IReadOnlyList<Stmt>? otherwise = null;
        if (Match(TokenKind.Else))
        {
            Require(TokenKind.Colon, "После «иначе» нужен «:».");
            otherwise = ParseSuite();
        }

        return new IfStmt(keyword.Span, condition, then, otherwise);
    }

    ForStmt ParseFor()
    {
        Token keyword = Advance();
        Token name = Require(TokenKind.Identifier, "Ожидалось имя переменной цикла.");
        Require(TokenKind.In, "Ожидалось «в»/«in».");
        Expr sequence = ParseExpr();
        Require(TokenKind.Colon, "После выражения цикла нужен «:».");
        IReadOnlyList<Stmt> body = ParseSuite();
        return new ForStmt(keyword.Span, name.Text, sequence, body);
    }

    WhileStmt ParseWhile()
    {
        Token keyword = Advance();
        Expr condition = ParseExpr();
        Require(TokenKind.Colon, "После условия нужен «:».");
        IReadOnlyList<Stmt> body = ParseSuite();
        return new WhileStmt(keyword.Span, condition, body);
    }

    ReturnStmt ParseReturn()
    {
        Token keyword = Advance();
        Expr? value = Check(TokenKind.Newline) || Check(TokenKind.Dedent) || Check(TokenKind.Eof)
            ? null
            : ParseExpr();
        ExpectNewline();
        return new ReturnStmt(keyword.Span, value);
    }

    Stmt ParseAssignOrExpr()
    {
        SourceSpan start = Current.Span;
        Expr expr = ParseExpr();
        if (Match(TokenKind.Assign))
        {
            AssignTarget? target = ToTarget(expr);
            Expr value = ParseExpr();
            ExpectNewline();
            if (target == null)
            {
                Error(expr.Span, ScriptDiagnosticCodes.InvalidAssignmentTarget,
                    "Слева от «=» должна быть переменная, поле или индекс.");
                return new ExprStmt(start, expr);
            }

            return new AssignStmt(start, target, value);
        }

        ExpectNewline();
        return new ExprStmt(start, expr);
    }

    static AssignTarget? ToTarget(Expr expr) => expr switch
    {
        NameExpr name => new NameTarget(name.Span, name.Name),
        MemberExpr member => new MemberTarget(member.Span, member.Target, member.Name),
        IndexExpr index => new IndexTarget(index.Span, index.Target, index.Index),
        _ => null
    };

    // ---------------------------------------------------------------- expressions

    public Expr ParseExpr()
    {
        Expr from = ParseLogic();
        if (Match(TokenKind.DotDot))
        {
            Expr to = ParseLogic();
            return new RangeExpr(from.Span, from, to);
        }

        return from;
    }

    Expr ParseLogic()
    {
        Expr left = ParseCompare();
        while (Check(TokenKind.And) || Check(TokenKind.Or))
        {
            Token op = Advance();
            Expr right = ParseCompare();
            left = new BinaryExpr(left.Span,
                op.Kind == TokenKind.And ? BinaryOp.And : BinaryOp.Or, left, right);
        }

        return left;
    }

    Expr ParseCompare()
    {
        Expr left = ParseAdd();
        if (Check(TokenKind.Equal) || Check(TokenKind.NotEqual) || Check(TokenKind.Less)
            || Check(TokenKind.Greater) || Check(TokenKind.LessEqual) || Check(TokenKind.GreaterEqual))
        {
            Token op = Advance();
            Expr right = ParseAdd();
            return new BinaryExpr(left.Span, op.Kind switch
            {
                TokenKind.Equal => BinaryOp.Equal,
                TokenKind.NotEqual => BinaryOp.NotEqual,
                TokenKind.Less => BinaryOp.Less,
                TokenKind.Greater => BinaryOp.Greater,
                TokenKind.LessEqual => BinaryOp.LessEqual,
                _ => BinaryOp.GreaterEqual
            }, left, right);
        }

        return left;
    }

    Expr ParseAdd()
    {
        Expr left = ParseMul();
        while (Check(TokenKind.Plus) || Check(TokenKind.Minus))
        {
            Token op = Advance();
            Expr right = ParseMul();
            left = new BinaryExpr(left.Span,
                op.Kind == TokenKind.Plus ? BinaryOp.Add : BinaryOp.Subtract, left, right);
        }

        return left;
    }

    Expr ParseMul()
    {
        Expr left = ParseUnary();
        while (Check(TokenKind.Star) || Check(TokenKind.Slash) || Check(TokenKind.Percent))
        {
            Token op = Advance();
            Expr right = ParseUnary();
            left = new BinaryExpr(left.Span, op.Kind switch
            {
                TokenKind.Star => BinaryOp.Multiply,
                TokenKind.Slash => BinaryOp.Divide,
                _ => BinaryOp.Modulo
            }, left, right);
        }

        return left;
    }

    Expr ParseUnary()
    {
        if (Check(TokenKind.Minus) || Check(TokenKind.Not))
        {
            Token op = Advance();
            Expr operand = ParseUnary();
            return new UnaryExpr(op.Span, op.Kind == TokenKind.Minus ? UnaryOp.Negate : UnaryOp.Not, operand);
        }

        return ParsePostfix();
    }

    Expr ParsePostfix()
    {
        Expr expr = ParsePrimary();
        while (true)
        {
            if (Match(TokenKind.Dot))
            {
                Token name = Require(TokenKind.Identifier, "После «.» нужен член.");
                if (Match(TokenKind.LParen))
                {
                    IReadOnlyList<CallArg> args = ParseCallArgs(TokenKind.RParen);
                    expr = new CallExpr(expr.Span, new MemberExpr(name.Span, expr, name.Text), args);
                }
                else
                {
                    expr = new MemberExpr(name.Span, expr, name.Text);
                }
            }
            else if (Match(TokenKind.LBracket))
            {
                Expr indexExpr = ParseExpr();
                Require(TokenKind.RBracket, "Закрывающая скобка индекса.");
                expr = new IndexExpr(expr.Span, expr, indexExpr);
            }
            else if (Match(TokenKind.LParen))
            {
                IReadOnlyList<CallArg> args = ParseCallArgs(TokenKind.RParen);
                expr = new CallExpr(expr.Span, expr, args);
            }
            else
            {
                return expr;
            }
        }
    }

    Expr ParsePrimary()
    {
        Token token = Current;
        switch (token.Kind)
        {
            case TokenKind.Number:
                Advance();
                return new NumberExpr(token.Span, token.Text);
            case TokenKind.String:
                Advance();
                return new StringExpr(token.Span, token.Text);
            case TokenKind.True:
                Advance();
                return new BoolExpr(token.Span, true);
            case TokenKind.False:
                Advance();
                return new BoolExpr(token.Span, false);
            case TokenKind.Null:
                Advance();
                return new NullExpr(token.Span);
            case TokenKind.Self:
                Advance();
                return new NameExpr(token.Span, "self");
            case TokenKind.Identifier:
                Advance();
                return new NameExpr(token.Span, token.Text);
            case TokenKind.LParen:
            {
                Advance();
                Expr inner = ParseExpr();
                Require(TokenKind.RParen, "Закрывающая скобка выражения.");
                return inner;
            }
            case TokenKind.LBracket:
                return ParseList();
            case TokenKind.LBrace:
                return ParseDict();
            default:
                Error(token.Span, ScriptDiagnosticCodes.UnexpectedToken,
                    "Ожидалось выражение, найдено: " + Describe(token) + ".");
                throw new ParseRecovery();
        }
    }

    ListExpr ParseList()
    {
        Token open = Advance();
        var items = new List<Expr>();
        if (!Check(TokenKind.RBracket))
        {
            items.Add(ParseExpr());
            while (Match(TokenKind.Comma))
            {
                if (Check(TokenKind.RBracket))
                    break;
                items.Add(ParseExpr());
            }
        }

        Require(TokenKind.RBracket, "Закрывающая «]» списка.");
        return new ListExpr(open.Span, items);
    }

    DictExpr ParseDict()
    {
        Token open = Advance();
        var entries = new List<DictEntry>();
        if (!Check(TokenKind.RBrace))
        {
            entries.Add(ParseDictEntry());
            while (Match(TokenKind.Comma))
            {
                if (Check(TokenKind.RBrace))
                    break;
                entries.Add(ParseDictEntry());
            }
        }

        Require(TokenKind.RBrace, "Закрывающая «}» словаря.");
        return new DictExpr(open.Span, entries);
    }

    DictEntry ParseDictEntry()
    {
        Token key;
        if (Check(TokenKind.String))
            key = Advance();
        else if (Check(TokenKind.Identifier))
            key = Advance();
        else
        {
            Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken,
                "Ключом словаря должна быть строка или имя.");
            throw new ParseRecovery();
        }

        Require(TokenKind.Colon, "После ключа словаря нужен «:».");
        Expr value = ParseExpr();
        return new DictEntry(key.Span, key.Text, value);
    }

    IReadOnlyList<CallArg> ParseCallArgs(TokenKind closing)
    {
        var args = new List<CallArg>();
        if (!Check(closing))
        {
            args.Add(ParseCallArg());
            while (Match(TokenKind.Comma))
            {
                if (Check(closing))
                    break;
                args.Add(ParseCallArg());
            }
        }

        Require(closing, closing == TokenKind.RParen ? "Закрывающая «)»." : "Закрывающая скобка.");
        return args;
    }

    CallArg ParseCallArg()
    {
        if (Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Assign)
        {
            Token name = Advance();
            Advance(); // =
            Expr value = ParseExpr();
            return new CallArg(name.Span, name.Text, value);
        }

        Expr positional = ParseExpr();
        return new CallArg(positional.Span, null, positional);
    }

    // ---------------------------------------------------------------- recipe

    /// <summary>Parses a recipe file (spec.md §11).</summary>
    public Recipe ParseRecipe()
    {
        var entries = new List<RecipeEntry>();
        SourceSpan start = Current.Span;
        while (!Check(TokenKind.Eof))
        {
            if (Match(TokenKind.Newline))
                continue;
            if (Check(TokenKind.Indent))
            {
                Error(Current.Span, ScriptDiagnosticCodes.UnexpectedIndent, "Неожиданный отступ в рецепте.");
                SkipStrayBlock();
                continue;
            }

            if (Check(TokenKind.Dedent))
            {
                Advance();
                continue;
            }

            try
            {
                entries.Add(ParseRecipeEntry());
            }
            catch (ParseRecovery)
            {
                SynchronizeLine();
            }
        }

        return new Recipe(start, entries);
    }

    RecipeEntry ParseRecipeEntry()
    {
        Token token = Current;
        if (Check(TokenKind.Mode))
        {
            Advance();
            Require(TokenKind.Assign, "После «режим» нужен «=».");
            if (Match(TokenKind.Manual))
            {
                ExpectNewline();
                return new ModeEntry(token.Span, true);
            }

            if (Match(TokenKind.Auto))
            {
                ExpectNewline();
                return new ModeEntry(token.Span, false);
            }

            Error(Current.Span, ScriptDiagnosticCodes.MissingRecipeValue,
                "Режим должен быть «ручной»/«manual» или «авто»/«auto».");
            throw new ParseRecovery();
        }

        if (Check(TokenKind.Layers))
        {
            Advance();
            Require(TokenKind.Assign, "После «слои» нужен «=».");
            if (!Check(TokenKind.LBracket))
            {
                Error(Current.Span, ScriptDiagnosticCodes.MissingRecipeValue,
                    "Слои задаются списком [\"...\", ...].");
                throw new ParseRecovery();
            }

            ListExpr list = ParseList();
            ExpectNewline();
            return new LayersEntry(token.Span, list.Items);
        }

        if (Check(TokenKind.Identifier))
        {
            Token name = Advance();
            Require(TokenKind.Assign, "После имени экземпляра нужен «=».");
            Require(TokenKind.Use, "Ожидалось «использовать»/«use».");
            Token generator = Require(TokenKind.String, "После «использовать» нужна строка с именем генератора.");
            string? layer = null;
            if (Match(TokenKind.In))
            {
                Token layerName = Require(TokenKind.Identifier,
                    "После «в»/«in» ожидалось «слое»/«layer».");
                if (layerName.Text is not ("слое" or "layer"))
                {
                    Error(layerName.Span, ScriptDiagnosticCodes.UnexpectedToken,
                        "Ожидалось «в слое»/«in layer», найдено: " + layerName.Text + ".");
                    throw new ParseRecovery();
                }

                layer = Require(TokenKind.String, "После «в слое» нужна строка с именем слоя.").Text;
            }

            DictExpr? parameters = null;
            if (Match(TokenKind.With))
            {
                if (!Check(TokenKind.LBrace))
                {
                    Error(Current.Span, ScriptDiagnosticCodes.MissingRecipeValue,
                        "Параметры экземпляра задаются словарём { имя: значение }.");
                    throw new ParseRecovery();
                }

                parameters = ParseDict();
            }

            ExpectNewline();
            return new InstanceEntry(name.Span, name.Text, generator.Text, layer, parameters);
        }

        Error(token.Span, ScriptDiagnosticCodes.RecipeEntryExpected,
            "Ожидалась строка рецепта: режим, слои или имя = использовать \"...\".");
        throw new ParseRecovery();
    }

    // ---------------------------------------------------------------- tokens

    Token Current => tokens[Math.Min(index, tokens.Count - 1)];

    Token Peek(int offset) => tokens[Math.Min(index + offset, tokens.Count - 1)];

    bool Check(TokenKind kind) => Current.Kind == kind;

    bool Match(TokenKind kind)
    {
        if (!Check(kind))
            return false;
        index++;
        return true;
    }

    Token Advance()
    {
        Token token = Current;
        if (index < tokens.Count - 1)
            index++;
        return token;
    }

    Token Require(TokenKind kind, string message)
    {
        if (Match(kind))
            return tokens[index - 1];
        Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken, message + " Найдено: " + Describe(Current) + ".");
        throw new ParseRecovery();
    }

    string RequireName(string message)
    {
        if (Check(TokenKind.Identifier))
            return Advance().Text;
        Error(Current.Span, ScriptDiagnosticCodes.ExpectedName, message);
        throw new ParseRecovery();
    }

    void ExpectNewline()
    {
        if (Match(TokenKind.Newline))
            return;
        if (Check(TokenKind.Eof) || Check(TokenKind.Dedent))
            return;
        Error(Current.Span, ScriptDiagnosticCodes.UnexpectedToken,
            "Ожидался конец строки, найдено: " + Describe(Current) + ".");
        throw new ParseRecovery();
    }

    /// <summary>Russian and English decorator argument names are one canonical name.</summary>
    static string CanonicalDecoratorArg(string name) => name switch
    {
        "слой" => "layer",
        "порядок" => "order",
        "радиус" => "radius",
        "изолированно" => "isolated",
        "состояние" => "state",
        _ => name
    };

    static string Describe(Token token) => token.Kind switch
    {
        TokenKind.Eof => "конец файла",
        TokenKind.Newline => "конец строки",
        TokenKind.Indent => "отступ",
        TokenKind.Dedent => "конец блока",
        _ => "«" + token.Text + "»"
    };

    void Error(SourceSpan span, string code, string message) =>
        diagnostics.Add(new ScriptDiagnostic(File, span.Line, span.Column, code, ScriptSeverity.Error, message));

    /// <summary>Skips to the end of the current logical line.</summary>
    void SynchronizeLine()
    {
        while (!Check(TokenKind.Eof))
        {
            if (Check(TokenKind.Newline))
            {
                Advance();
                return;
            }

            if (Check(TokenKind.Dedent))
                return;
            Advance();
        }
    }

    /// <summary>Skips an INDENT block during error recovery.</summary>
    void SkipStrayBlock()
    {
        int depth = 0;
        while (!Check(TokenKind.Eof))
        {
            if (Check(TokenKind.Indent))
            {
                depth++;
                Advance();
                continue;
            }

            if (Check(TokenKind.Dedent))
            {
                depth--;
                Advance();
                if (depth <= 0)
                    return;
                continue;
            }

            Advance();
        }
    }

    sealed class ParseRecovery : Exception
    {
    }
}

/// <summary>Result of a script or recipe parse.</summary>
public sealed record ParseResult(Module? Module, Recipe? Recipe, IReadOnlyList<ScriptDiagnostic> Diagnostics)
{
    public bool Ok => Diagnostics.All(d => d.Severity != ScriptSeverity.Error);
}

public static class ScriptParser
{
    public static ParseResult ParseScript(string file, string source)
    {
        var lexer = new Lexer(file, source);
        IReadOnlyList<Token> tokens = lexer.Tokenize();
        if (lexer.Diagnostics.Count > 0)
            return new ParseResult(null, null, lexer.Diagnostics);

        var parser = new Parser(file, tokens);
        Module module = parser.ParseModule();
        return new ParseResult(module, null, parser.Diagnostics);
    }

    public static ParseResult ParseRecipe(string file, string source)
    {
        var lexer = new Lexer(file, source);
        IReadOnlyList<Token> tokens = lexer.Tokenize();
        if (lexer.Diagnostics.Count > 0)
            return new ParseResult(null, null, lexer.Diagnostics);

        var parser = new Parser(file, tokens);
        Recipe recipe = parser.ParseRecipe();
        return new ParseResult(null, recipe, parser.Diagnostics);
    }
}
