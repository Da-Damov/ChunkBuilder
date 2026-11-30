using Avalonia.Controls;

namespace ChunkBuilder.Views;

/// <summary>
/// Общая раскладка оболочки для ПК и Android: навигация сверху/снизу/слева/справа.
/// Модальный слой и тосты остаются в окнах, чтобы сохранить их платформенный вид.
/// </summary>
public partial class ShellLayout : UserControl
{
    public ShellLayout()
    {
        InitializeComponent();
    }
}
