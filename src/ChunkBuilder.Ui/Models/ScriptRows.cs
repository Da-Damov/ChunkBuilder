using System.Collections.ObjectModel;
using System.Globalization;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.Models;

/// <summary>Слой рецепта для списка «Генерация → Скрипты».</summary>
public sealed class ScriptLayerRow
{
    public ScriptLayerRow(string name, int index, IReadOnlyList<ScriptInstanceRow> instances)
    {
        Name = name;
        IndexText = (index + 1).ToString(CultureInfo.InvariantCulture);
        Instances = new ObservableCollection<ScriptInstanceRow>(instances);
    }

    public string Name { get; }
    public string IndexText { get; }
    public ObservableCollection<ScriptInstanceRow> Instances { get; }
    public bool HasInstances => Instances.Count > 0;
    public string InstanceCountText =>
        "экземпляров: " + Instances.Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Экземпляр генератора в слое: карточка с параметрами.</summary>
public sealed class ScriptInstanceRow
{
    public ScriptInstanceRow(
        string name,
        string generator,
        string layer,
        int radius,
        string stateMode,
        bool isolated,
        IReadOnlyList<ScriptParameterRow> parameters)
    {
        Name = name;
        Generator = generator;
        Layer = layer;
        RadiusText = "радиус: " + radius.ToString(CultureInfo.InvariantCulture);
        StateText = stateMode == "run" ? "состояние: прогон" : "состояние: чанк";
        Isolated = isolated;
        Parameters = new ObservableCollection<ScriptParameterRow>(parameters);
    }

    public string Name { get; }
    public string Generator { get; }
    public string Layer { get; }
    public string RadiusText { get; }
    public string StateText { get; }
    public bool Isolated { get; }
    public ObservableCollection<ScriptParameterRow> Parameters { get; }
    public bool HasParameters => Parameters.Count > 0;
}

/// <summary>Параметр генератора, отображаемый в карточке экземпляра.</summary>
public sealed class ScriptParameterRow
{
    public ScriptParameterRow(string name, string type, string valueText)
    {
        Name = name;
        Type = type;
        ValueText = valueText;
    }

    public string Name { get; }
    public string Type { get; }
    public string ValueText { get; }

    public string TypeLabel => Type switch
    {
        "number" => "число",
        "string" => "строка",
        "bool" => "логический",
        "list" => "список",
        "dict" => "словарь",
        _ => Type
    };
}

/// <summary>Строка диагностики компиляции скриптов.</summary>
public sealed class ScriptDiagnosticRow
{
    public ScriptDiagnosticRow(ScriptDiagnostic diagnostic)
    {
        string file = string.IsNullOrWhiteSpace(diagnostic.File)
            ? "—"
            : Path.GetFileName(diagnostic.File);
        FileName = file;
        Location = file + ":" + diagnostic.Line.ToString(CultureInfo.InvariantCulture)
            + ":" + diagnostic.Column.ToString(CultureInfo.InvariantCulture);
        SeverityText = diagnostic.Severity == ScriptSeverity.Error ? "ошибка" : "предупреждение";
        IsError = diagnostic.Severity == ScriptSeverity.Error;
        Message = diagnostic.Message;
        Code = diagnostic.Code;
    }

    public string FileName { get; }
    public string Location { get; }
    public string SeverityText { get; }
    public bool IsError { get; }
    public string Message { get; }
    public string Code { get; }
}

/// <summary>Пункт выбора политики бэкапа в настройках запуска скриптов.</summary>
public sealed record ScriptBackupOption(string Label, ScriptBackupMode Mode);
