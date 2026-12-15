using System;
using Avalonia;
using Avalonia.Dialogs;

namespace ChunkBuilder.Desktop;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        // На Linux системный пикер папок часто недоступен (нет XDG-портала/DBus), и «Обзор…»
        // молча ничего не открывает. Встроенный диалог Avalonia работает без файлового менеджера.
        if (OperatingSystem.IsLinux())
            builder = builder.UseManagedSystemDialogs();

        return builder;
    }
}
