using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using ChunkBuilder.Models;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views;
using ChunkBuilder.Views.Dialogs;

namespace ChunkBuilder.Services;

/// <summary>
/// Диалоги в стиле прототипа: модальный оверлей внутри приложения.
/// Если оверлей не подключён (например, в тестах), используется отдельное окно.
/// </summary>
public sealed class AvaloniaDialogService : IDialogService
{
    public static Control? Owner { get; set; }

    /// <summary>Подключается оболочкой: показывает/скрывает_CONTENT диалог.</summary>
    public static Action<ViewModelBase?>? DialogHost { get; set; }

    private static Window? OwnerWindow =>
        Owner as Window ?? (Owner is null ? null : TopLevel.GetTopLevel(Owner) as Window);

    public static void ShowOverlay(ViewModelBase dialog) => DialogHost?.Invoke(dialog);
    public static void CloseOverlay() => DialogHost?.Invoke(null);

    public async Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false)
    {
        var vm = new ConfirmationDialogViewModel(title, message, confirmLabel, danger);
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Confirmed += () => result.TrySetResult(true);
        vm.Cancelled += () => result.TrySetResult(false);

        if (DialogHost is not null)
        {
            DialogHost(vm);
            try
            {
                return await result.Task.WaitAsync(ct);
            }
            finally
            {
                DialogHost(null);
            }
        }

        Window? owner = OwnerWindow;
        if (owner is null) return true;

        var dialog = new ConfirmationDialog(vm)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        return await dialog.ShowDialog<bool>(owner);
    }

    public async Task ShowReportAsync(OperationReport report, CancellationToken ct)
    {
        var vm = new ReportDialogViewModel(report);
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Closed += () => closed.TrySetResult(true);

        if (DialogHost is not null)
        {
            DialogHost(vm);
            try
            {
                await closed.Task.WaitAsync(ct);
            }
            finally
            {
                DialogHost(null);
            }
            return;
        }

        Window? owner = OwnerWindow;
        if (owner is null) return;

        var dialog = new ReportDialog(vm)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        await dialog.ShowDialog<bool>(owner);
    }

    public Task<string?> PickFolderAsync(string title, CancellationToken ct) =>
        Owner is null
            ? Task.FromResult<string?>(null)
            : FolderPickerHelper.PickFolderAsync(Owner, title);

    public Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct) =>
        Owner is null
            ? Task.FromResult<string?>(null)
            : FolderPickerHelper.PickFileAsync(Owner, title, filterPattern);
}
