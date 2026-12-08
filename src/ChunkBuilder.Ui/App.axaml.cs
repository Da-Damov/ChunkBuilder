using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.Views;

namespace ChunkBuilder;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new AppServices();
        ApplyPlatformResources();

        // Системная тема опрашивается один раз при старте; ручной выбор перекрывает её
        // до нажатия «Авто» в настройках.
        services.Theme.ApplyStartupTheme();
        services.UiPreferences.ApplyResources();

        var shell = new MainWindowViewModel(services);

        // Диалоги показываются оверлеем оболочки.
        AvaloniaDialogService.DialogHost = shell.SetActiveDialog;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = shell };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            // Android и другие мобильные платформы.
            singleView.MainView = new MobileMainWindow { DataContext = shell };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Платформенная шкала: на Android зона нажатия кнопок и полей не меньше 48 dp,
    /// на десктопе остаётся компактная высота. Значения живут в ресурсах App.axaml.
    /// </summary>
    void ApplyPlatformResources()
    {
        if (!OperatingSystem.IsAndroid())
            return;
        Resources["ControlHeight"] = 48d;
        Resources["ControlPadding"] = new Thickness(16, 0);
        Resources["CompactPadding"] = new Thickness(10, 0);
        Resources["CardPadding"] = new Thickness(12);
        Resources["BottomNavFontSize"] = 9.5d;
        Resources["BottomNavIconSize"] = 16d;
        Resources["TinyButtonSize"] = 32d;
    }
}
