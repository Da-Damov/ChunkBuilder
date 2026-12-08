using ChunkBuilder.Scripting;

namespace ChunkBuilder.Models;

/// <summary>Пункт выбора политики бэкапа в настройках и при запуске скриптов.</summary>
public sealed record ScriptBackupOption(string Label, ScriptBackupMode Mode);
