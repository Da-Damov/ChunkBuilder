using System.Windows.Input;

namespace ChunkBuilder.Models;

/// <summary>Пункт боковой навигации / нижних вкладок.</summary>
public sealed class NavigationItem : ObservableObject
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    /// <summary>Ключ иконки из Assets/Icons (имя файла без расширения).</summary>
    public string IconKey { get; init; } = string.Empty;
    public ICommand Command { get; init; } = null!;
    public object? ViewModel { get; init; }

    private bool isActive;
    public bool IsActive
    {
        get => isActive;
        set => SetProperty(ref isActive, value);
    }
}
