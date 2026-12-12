namespace ChunkBuilder.ViewModels;

/// <summary>
/// Виды пунктов выпадающего списка пресетов.
/// </summary>
public enum PresetPickerKind
{
    Own,          // «Свой»
    Drafts,       // «Черновики»
    Terrain,      // Рельеф (встроенный генератор)
    Fields,       // Поля
    Beautiful,    // Красивый мир
    Scripts,      // Готовые скриптовые пресеты
    Menu,         // Меню «…»
}
