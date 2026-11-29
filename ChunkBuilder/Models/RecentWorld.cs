using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChunkBuilder.Models;

/// <summary>Запись истории недавних миров (не больше 10 в настройках).</summary>
public sealed class RecentWorld : ObservableObject
{
    private string name = string.Empty;
    private string path = string.Empty;
    private string version = "—";
    private DateTimeOffset lastOpened = DateTimeOffset.Now;
    private bool isPinned;

    public string Name { get => name; set => SetProperty(ref name, value); }
    public string Path { get => path; set => SetProperty(ref path, value); }
    public string Version { get => version; set => SetProperty(ref version, value); }
    public DateTimeOffset LastOpened
    {
        get => lastOpened;
        set
        {
            if (SetProperty(ref lastOpened, value))
                OnPropertyChanged(nameof(LastOpenedText));
        }
    }
    public bool IsPinned
    {
        get => isPinned;
        set
        {
            if (SetProperty(ref isPinned, value))
                OnPropertyChanged(nameof(PinLabel));
        }
    }

    public string LastOpenedText => LastOpened.ToString("dd.MM.yyyy", CultureInfo.GetCultureInfo("ru-RU"));
    public string PinLabel => IsPinned ? "Открепить" : "Закрепить";
}
