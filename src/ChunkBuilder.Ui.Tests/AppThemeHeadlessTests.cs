using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Themes.Fluent2;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Настоящая тема приложения (Styles/AppResources.axaml + AppStyles.axaml) применяется
/// к MainWindow. Ловит несовпадения типов ресурсов и свойств, которые видны только в рантайме
/// и не проявляются при сборке или в тестах без темы.
/// </summary>
public class AppThemeHeadlessTests
{
    static bool installed;

    [AvaloniaFact]
    public void RealAppTheme_MountsMainWindow()
    {
        InstallRealTheme();
        using var f = new PresetGenerationFixture();
        var shell = new MainWindowViewModel(f.Services, f.Dialogs);
        var window = new MainWindow { DataContext = shell };
        window.Show();
        Assert.NotNull(window.Content);
        window.Close();
    }

    static void InstallRealTheme()
    {
        if (installed || Application.Current is not { } app)
            return;
        installed = true;

        if (app.Resources is ResourceDictionary dictionary)
        {
            var resources = (ResourceDictionary)Load("avares://ChunkBuilder.Ui/Styles/AppResources.axaml");
            dictionary.MergedDictionaries.Add(resources);
        }

        // Тема могла быть добавлена другим тестом: оставляем ровно одну, из AppStyles.
        for (int i = app.Styles.Count - 1; i >= 0; i--)
        {
            if (app.Styles[i] is Fluent2Theme)
                app.Styles.RemoveAt(i);
        }

        var styles = (Styles)Load("avares://ChunkBuilder.Ui/Styles/AppStyles.axaml");
        app.Styles.Add(styles);
    }

    static object Load(string path)
    {
        var uri = new Uri(path);
        return AvaloniaXamlLoader.Load(uri, uri);
    }
}
