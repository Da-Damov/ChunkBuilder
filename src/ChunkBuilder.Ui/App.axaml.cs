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

        // Системная тема опрашивается один раз при старте; ручной выбор перекрывает её
        // до нажатия «Авто» в настройках.
        services.Theme.ApplyStartupTheme();
        services.UiPreferences.ApplyResources();

        var shell = new MainWindowViewModel(services);

        // Диалоги показываются в оверлее оболочки, как в HTML-прототипе.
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
}
