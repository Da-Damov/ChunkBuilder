using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>Недавний мир Core WorldInfo + локальная для UI метка «закреплён».</summary>
public sealed class RecentWorldRow : ObservableObject
{
    private bool isPinned;

    public RecentWorldRow(string name, string path, DateTime lastOpenedUtc, bool exists)
    {
        Name = name;
        Path = path;
        LastOpenedUtc = lastOpenedUtc;
        Exists = exists;
    }

    public string Name { get; }
    public string Path { get; }
    public DateTime LastOpenedUtc { get; }
    public bool Exists { get; }

    public bool IsPinned
    {
        get => isPinned;
        set => SetProperty(ref isPinned, value);
    }

    public string LastOpenedText => LastOpenedUtc.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.GetCultureInfo("ru-RU"));
    public string PinLabel => IsPinned ? "Открепить" : "Закрепить";
    public string ExistenceText => Exists ? string.Empty : "путь отсутствует";
}
