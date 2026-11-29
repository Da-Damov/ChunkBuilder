using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;

namespace ChunkBuilder.Models;

/// <summary>Пункт боковой навигации / нижних вкладок.</summary>
public sealed class NavigationItem : ObservableObject
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Glyph { get; init; } = "•";
    public ICommand Command { get; init; } = null!;
    public object? ViewModel { get; init; }

    private bool isActive;
    public bool IsActive
    {
        get => isActive;
        set => SetProperty(ref isActive, value);
    }
}
