using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using ChunkBuilder.Scripting;
using ChunkBuilder.Views.Controls;

namespace ChunkBuilder.Models;

/// <summary>Строка виртуализованного списка пресетов в браузере раздела «Генерация».</summary>
public sealed class PresetListItem : ObservableObject
{
    private bool favorite;
    private bool recent;

    public PresetListItem(PresetEntry entry, bool favorite, bool recent)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        this.favorite = favorite;
        this.recent = recent;
    }

    public PresetEntry Entry { get; }

    public string Id => Entry.Id;
    public string Name => Entry.NameOrFolder;
    public string Description => Entry.Description;
    public string FolderPath => Entry.FolderPath;
    public bool IsBroken => Entry.IsBroken;
    public bool IsShadowed => !string.IsNullOrEmpty(Entry.ShadowedBy);
    public bool IsTerrain => Entry.Runtime == PresetRuntime.Terrain;
    public string RuntimeText => IsTerrain ? "Рельеф" : "Скрипты";
    public string SourceText => Entry.Source == PresetSource.BuiltIn ? "встроенный" : "пользовательский";
    public string TagsText => string.Join(" · ", Entry.Tags);
    public string IconText => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    public IReadOnlyList<PresetDiagnostic> Diagnostics => Entry.Diagnostics;
    public bool HasTags => Entry.Tags.Count > 0;

    public string Summary
    {
        get
        {
            string text = RuntimeText + " · " + SourceText;
            if (IsShadowed)
                text += " · скрыт";
            if (IsBroken)
                text += " · ошибка";
            return text;
        }
    }

    public string ErrorText => Entry.Diagnostics
        .FirstOrDefault(d => d.Severity == PresetSeverity.Error)?.Message
        ?? (IsBroken ? "Пресет не читается." : "");

    public bool HasError => ErrorText.Length > 0;

    public bool IsFavorite
    {
        get => favorite;
        set => SetProperty(ref favorite, value);
    }

    public bool IsRecent
    {
        get => recent;
        set => SetProperty(ref recent, value);
    }
}

/// <summary>Чип-фильтр тега: выбранные теги сужают список.</summary>
public sealed class PresetTagChip : ObservableObject
{
    private bool selected;

    public PresetTagChip(string tag) => Tag = tag;

    public string Tag { get; }

    public bool IsSelected
    {
        get => selected;
        set => SetProperty(ref selected, value);
    }

    /// <summary>Переключение чипа задаётся строкой списка, чтобы XAML не искал команду родителя.</summary>
    public System.Windows.Input.ICommand? ToggleCommand { get; set; }
}

/// <summary>Строка панели диагностики пресета (каталог и компиляция).</summary>
public sealed class PresetDiagnosticRow
{
    public PresetDiagnosticRow(PresetDiagnostic diagnostic, ICommand? openCommand = null)
    {
        Code = diagnostic.Code;
        Message = diagnostic.Message;
        IsError = diagnostic.Severity == PresetSeverity.Error;
        SeverityText = IsError ? "ошибка" : "предупреждение";
        string file = string.IsNullOrWhiteSpace(diagnostic.Path)
            ? "—"
            : System.IO.Path.GetFileName(diagnostic.Path);
        Location = diagnostic.Line > 0
            ? file + ":" + diagnostic.Line.ToString(CultureInfo.InvariantCulture)
              + ":" + diagnostic.Column.ToString(CultureInfo.InvariantCulture)
            : file;
        Path = diagnostic.Path;
        Line = diagnostic.Line;
        OpenCommand = openCommand;
    }

    public string Code { get; }
    public string Message { get; }
    public string SeverityText { get; }
    public bool IsError { get; }
    public string Location { get; }
    public string Path { get; }
    public int Line { get; }
    public ICommand? OpenCommand { get; }
    public bool HasOpenCommand => OpenCommand != null;
}

/// <summary>Вариант области превью: 1/2/4/8/16 чанков по стороне.</summary>
public sealed class PreviewSizeOption : ObservableObject
{
    private bool isSelected;

    public PreviewSizeOption(int chunks, string label) { Chunks = chunks; Label = label; }

    public int Chunks { get; }
    public string Label { get; }

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Принудительно обновить привязку после клика по уже выбранной ячейке.</summary>
    public void NotifySelected() => OnPropertyChanged(nameof(IsSelected));

    public System.Windows.Input.ICommand? SelectCommand { get; set; }

    public override string ToString() => Label;
}

/// <summary>Строка легенды превью: верхний блок области и его цвет.</summary>
public sealed class PresetLegendRow
{
    public PresetLegendRow(ushort blockId, int count)
    {
        BlockId = blockId;
        Count = count;
        BlockEntry? entry = BlockResolver.FindId(blockId);
        Label = entry is { } found ? found.Label : "ID " + blockId.ToString(CultureInfo.InvariantCulture);
        Color = HeightmapPreview.BlockColor(blockId);
        Brush = new SolidColorBrush(Color);
        CountText = count.ToString(CultureInfo.InvariantCulture);
    }

    public ushort BlockId { get; }
    public int Count { get; }
    public string Label { get; }
    public string CountText { get; }
    public Color Color { get; }
    public IBrush Brush { get; }
}

/// <summary>Файл пресета в дереве редактора скриптов/построек.</summary>
public sealed class PresetFileItem
{
    public PresetFileItem(string relativePath, bool usedByNodes)
    {
        RelativePath = relativePath.Replace('\\', '/');
        UsedByNodes = usedByNodes;
        FileName = Path.GetFileName(RelativePath);
        IsScript = RelativePath.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase);
        IsBuild = RelativePath.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase);
        KindText = IsScript ? "скрипт" : IsBuild ? "постройка" : "файл";
    }

    public string RelativePath { get; }
    public string FileName { get; }
    public bool IsScript { get; }
    public bool IsBuild { get; }
    public bool UsedByNodes { get; }
    public string KindText { get; }
    public string UsedText => UsedByNodes ? "используется узлами" : "";
}

/// <summary>Элемент пула построек слоя или глобального пула.</summary>
public sealed class PresetBuildPoolRow
{
    public PresetBuildPoolRow(string relativePath, ICommand? removeCommand = null)
    {
        RelativePath = relativePath;
        RemoveCommand = removeCommand;
    }

    public string RelativePath { get; }
    public string FileName => Path.GetFileName(RelativePath);
    public ICommand? RemoveCommand { get; }
}

/// <summary>Тег пресета с кнопкой удаления в редакторе.</summary>
public sealed class PresetTagRow
{
    public PresetTagRow(string tag, ICommand removeCommand)
    {
        Tag = tag;
        RemoveCommand = removeCommand;
    }

    public string Tag { get; }
    public ICommand RemoveCommand { get; }
}

/// <summary>Пункт выбора политики бэкапа при запуске пресета.</summary>
public sealed record PresetBackupOption(string Label, PresetBackupMode Mode);
