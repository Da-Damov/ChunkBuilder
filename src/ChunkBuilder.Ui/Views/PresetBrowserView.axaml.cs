using System.Diagnostics;
using Avalonia.Controls;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

public partial class PresetBrowserView : UserControl
{
    PresetBrowserViewModel? attached;

    public PresetBrowserView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
    }

    void Attach()
    {
        if (attached != null)
            attached.OpenFolderRequested -= OpenFolder;
        attached = DataContext as PresetBrowserViewModel;
        if (attached != null)
            attached.OpenFolderRequested += OpenFolder;
    }

    /// <summary>Открыть папку пресета средствами ОС (кнопка видна только на десктопе).</summary>
    static void OpenFolder(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start("explorer.exe", path);
            else if (OperatingSystem.IsMacOS())
                Process.Start("open", path);
            else
                Process.Start("xdg-open", path);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                          or InvalidOperationException or IOException
                                          or PlatformNotSupportedException or NotSupportedException)
        {
            // Нет файлового менеджера: тихо, папка остаётся доступной иначе.
        }
    }
}
