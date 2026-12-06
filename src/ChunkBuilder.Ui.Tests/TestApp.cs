using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace ChunkBuilder.Ui.Tests;

/// <summary>Тестовое приложение для headless-прогонок Avalonia UI без оконного менеджера.</summary>
public class TestApp : Avalonia.Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
    }
}
