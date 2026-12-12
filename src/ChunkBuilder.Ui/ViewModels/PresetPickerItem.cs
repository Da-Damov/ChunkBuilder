using System.Collections.ObjectModel;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Представляет пункт выпадающего списка пресетов.
/// </summary>
public sealed class PresetPickerItem : ViewModelBase
{
    public string DisplayName { get; set; } = "";
    public PresetPickerKind Kind { get; set; }
    public PresetEntry? Entry { get; set; }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }
    private bool _isSelected;

    // Действия при выборе (вызываются из PresetPickerViewModel)
    public Action? OnSelect { get; set; }

    /// <summary>ComboBox без ItemTemplate не должен показывать имя типа.</summary>
    public override string ToString() => DisplayName;

    // Для пунктов с подменю (Черновики, готовые пресеты)
    private ObservableCollection<PresetPickerSubItem>? subItems;
    public ObservableCollection<PresetPickerSubItem>? SubItems
    {
        get => subItems;
        set
        {
            if (ReferenceEquals(subItems, value))
                return;
            subItems = value;
            OnPropertyChanged();
        }
    }
}
