using System;
using System.Windows.Input;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Представляет подэлемент в списке пресетов (файл черновика или готовый пресет).
/// </summary>
public sealed class PresetPickerSubItem : ViewModelBase
{
    public string DisplayName { get; set; } = "";
    public PresetDraftInfo? DraftInfo { get; set; }
    public PresetEntry? Entry { get; set; }
    public string? EntryId => DraftInfo?.Id ?? Entry?.Id;

    // Действия при выборе или открытии папки
    public Action? OnSelect { get; set; }
    public Action? OnOpenFolder { get; set; }

    /// <summary>Команда выбора подэлемента (вызывается из DataTemplate кнопки).</summary>
    public ICommand? SelectCommand { get; set; }

    /// <summary>ComboBox без ItemTemplate не должен показывать имя типа.</summary>
    public override string ToString() => DisplayName;
}
