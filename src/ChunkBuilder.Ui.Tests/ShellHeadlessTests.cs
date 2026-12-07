using System;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ChunkBuilder.Converters;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;
using Xunit;

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Дымовые headless-тесты ПК-оболочки: реальные MainWindow/MobileMainWindow со всеми
/// разделами, шаблонами данных и конвертерами, как в App.axaml. Ловят ошибки привязок,
/// ресурсов и отсутствующих представлений без оконного менеджера.
/// </summary>
public class ShellHeadlessTests
{
    private static bool resourcesRegistered;

    private sealed class Fixture : IDisposable
    {
        private readonly string? oldConfig = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
        private readonly string? oldData = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");
        private readonly string root;

        public Fixture()
        {
            root = Path.Combine(Path.GetTempPath(), "chunkbuilder-shell-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", Path.Combine(root, "config"));
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", Path.Combine(root, "data"));

            Services = new AppServices();
            Dialogs = new FakeDialogService();
            Shell = new MainWindowViewModel(Services, Dialogs);
            RegisterResources();
        }

        public AppServices Services { get; }
        public FakeDialogService Dialogs { get; }
        public MainWindowViewModel Shell { get; }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_CONFIG", oldConfig);
            Environment.SetEnvironmentVariable("CHUNK_BUILDER_DATA", oldData);
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Те же ресурсы, что App.axaml: без них представления не находят конвертеры.</summary>
    private static void RegisterResources()
    {
        if (resourcesRegistered || Avalonia.Application.Current is not { } app)
            return;
        resourcesRegistered = true;

        if (app.Resources is ResourceDictionary resources)
        {
            resources["EnumToBool"] = new EnumToBoolConverter();
            resources["CollisionPolicyLabel"] = new CollisionPolicyLabelConverter();
            resources["ShellLayoutModeLabel"] = new ShellLayoutModeLabelConverter();
            resources["IconKey"] = new IconKeyConverter();
            resources["StatusBrushConverter"] = new StatusBrushConverter();
            resources["FileSizeConverter"] = new FileSizeConverter();
            resources["BlockEntryDisplay"] = new BlockEntryDisplayConverter();
        }

        app.DataTemplates.Add(new ViewLocator());
    }

    private static void NavigateAll(MainWindowViewModel shell)
    {
        foreach (NavigationItem item in shell.NavigationItems.ToList())
        {
            shell.NavigateCommand.Execute(item);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(item.ViewModel, shell.CurrentPage);
            Assert.Equal(item.Title, shell.PageTitle);
        }
    }

    [AvaloniaFact]
    public void DesktopShell_MountsAndNavigatesAllSections()
    {
        using var f = new Fixture();

        var window = new MainWindow { DataContext = f.Shell, Width = 1280, Height = 820 };
        window.Show();
        NavigateAll(f.Shell);
        window.Close();
    }

    [AvaloniaFact]
    public void MobileShell_MountsAndNavigatesAllSections()
    {
        using var f = new Fixture();

        Window window = new() { Width = 480, Height = 800 };
        var view = new MobileMainWindow { DataContext = f.Shell };
        window.Content = view;
        window.Show();
        NavigateAll(f.Shell);
        window.Close();
    }
}
