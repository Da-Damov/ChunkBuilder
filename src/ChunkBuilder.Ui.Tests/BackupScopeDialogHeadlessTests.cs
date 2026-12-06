using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using ChunkBuilder.Converters;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views.Dialogs;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(ChunkBuilder.Ui.Tests.TestAppBuilder))]

namespace ChunkBuilder.Ui.Tests;

/// <summary>
/// Headless-приёмка диалога бэкапа: реальный BackupScopeDialogViewModel + реальный
/// IDialogService (AvaloniaDialogService) поверх headless-сессии Avalonia.
/// </summary>
public class BackupScopeDialogHeadlessTests
{
    private readonly AvaloniaDialogService dialogService = new();
    private BackupScopeDialogViewModel? captured;

    private void HostDialog()
    {
        captured = null;
        AvaloniaDialogService.DialogHost = vm => captured = vm as BackupScopeDialogViewModel;
    }

    private void UnhostDialog()
    {
        AvaloniaDialogService.DialogHost = _ => { };
    }

    [AvaloniaFact]
    public async Task ConfirmBackupScopeAsync_UserConfirmsWholeWorld_ReturnsWholeWorld()
    {
        HostDialog();
        Task<BackupScopeChoice?> task = dialogService.ConfirmBackupScopeAsync(
            "Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2,
            new BackupScopeSelection { WorldPath = "/tmp/world" },
            new List<RecentWorldRow>(), "/tmp/world", CancellationToken.None);

        var vm = captured!;
        Assert.NotNull(vm);
        vm.SelectedScope = BackupScopeChoice.WholeWorld;
        vm.ConfirmCommand.Execute(null);

        BackupScopeChoice? choice = await task;
        Assert.Equal(BackupScopeChoice.WholeWorld, choice);
        UnhostDialog();
    }

    [AvaloniaFact]
    public async Task ConfirmBackupScopeAsync_UserConfirmsCustomRange_ReturnsCustomRange()
    {
        HostDialog();
        Task<BackupScopeChoice?> task = dialogService.ConfirmBackupScopeAsync(
            "Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2,
            new BackupScopeSelection { WorldPath = "/tmp/world" },
            new List<RecentWorldRow>(), "/tmp/world", CancellationToken.None);

        var vm = captured!;
        Assert.NotNull(vm);
        vm.SelectedScope = BackupScopeChoice.CustomRange;
        vm.ToIsEmpty = false;
        vm.ToX = 32;
        vm.ToZ = 64;
        vm.ToY = 0;
        vm.ConfirmCommand.Execute(null);

        BackupScopeChoice? choice = await task;
        Assert.Equal(BackupScopeChoice.CustomRange, choice);
        UnhostDialog();
    }

    [AvaloniaFact]
    public async Task ConfirmBackupScopeAsync_UserCancels_ReturnsNull()
    {
        HostDialog();
        Task<BackupScopeChoice?> task = dialogService.ConfirmBackupScopeAsync(
            "Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2,
            new BackupScopeSelection { WorldPath = "/tmp/world" },
            new List<RecentWorldRow>(), "/tmp/world", CancellationToken.None);

        var vm = captured!;
        Assert.NotNull(vm);
        vm.CancelCommand.Execute(null);

        BackupScopeChoice? choice = await task;
        Assert.Null(choice);
        UnhostDialog();
    }

    [AvaloniaFact]
    public void BackupScopeDialogView_MountsInHeadlessWindow()
    {
        BackupScopeDialogViewModel vm = new("Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2);
        ResourceDictionary resources = new();
        resources["EnumToBool"] = new EnumToBoolConverter();
        if (Application.Current?.Resources is ResourceDictionary appResources)
            appResources["EnumToBool"] = new EnumToBoolConverter();

        Window window = new() { Width = 640, Height = 480, Resources = resources };
        BackupScopeDialogView view = new() { DataContext = vm };
        window.Content = view;
        window.Show();
        Assert.NotNull(window.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void BackupScopeDialogViewModel_DefaultScopeIsCurrentRange()
    {
        BackupScopeDialogViewModel vm = new("Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2);

        Assert.Equal(BackupScopeChoice.CurrentRange, vm.SelectedScope);
        Assert.True(vm.IsCurrentRange);
        Assert.False(vm.IsCustomRange);
        Assert.False(vm.IsWholeWorld);
    }

    [AvaloniaFact]
    public void BackupScopeDialogViewModel_SelectionCarriesWorldRange()
    {
        BackupScopeSelection selection = new(
            WorldPath: "/tmp/world",
            From: new HudPoint(0, 64, 0),
            To: new HudPoint(32, 64, 0));
        BackupScopeDialogViewModel vm = new("Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2, selection,
            new List<RecentWorldRow>(), "/tmp/world");

        Assert.Equal(BackupScopeChoice.CurrentRange, vm.SelectedScope);
        Assert.Equal(0, vm.FromX);
        Assert.Equal(64, vm.FromZ);
        Assert.Equal(0, vm.FromY);
        Assert.Equal(32, vm.ToX);
        Assert.Equal(64, vm.ToZ);
        Assert.Equal(0, vm.ToY);
        Assert.False(vm.ToIsEmpty);
    }

    [AvaloniaFact]
    public void BackupScopeDialogViewModel_WholeWorldFlagWithoutSelection()
    {
        BackupScopeDialogViewModel vm = new("Мир", "HUD (0, 64, 0) .. (32, 64, 0)", 2);

        vm.SelectedScope = BackupScopeChoice.WholeWorld;
        Assert.True(vm.IsWholeWorld);
        Assert.False(vm.IsCurrentRange);
        Assert.False(vm.IsCustomRange);
    }
}

/// <summary>Headless-приёмка диалога конфликтов копирования: выбор политики replace/skip.</summary>
public class CopyConflictDialogHeadlessTests
{
    private readonly AvaloniaDialogService dialogService = new();
    private CopyConflictDialogViewModel? captured;

    private (CopyConflictDialogViewModel ViewModel, Task<BsBuildConflictOptions> Result) OpenDialog(
        CopyConflictReport report, BsBuildConflictOptions current)
    {
        captured = null;
        AvaloniaDialogService.DialogHost = vm => captured = vm as CopyConflictDialogViewModel;
        Task<BsBuildConflictOptions> task = dialogService.ConfirmCopyConflictsAsync(report, current, CancellationToken.None);
        Assert.NotNull(captured);
        return (captured!, task);
    }

    private void UnhostDialog()
    {
        AvaloniaDialogService.DialogHost = _ => { };
    }

    [AvaloniaFact]
    public async Task ConfirmCopyConflictsAsync_UserChoosesReplace_ReturnsReplaceOptions()
    {
        BsBuildConflictOptions current = new() { ChunkConflict = "replace", ChestConflict = "skip" };
        CopyConflictReport report = new(new List<string> { "region/0_0_0.chunk" }, new List<string>(), "replace", "skip");
        var (vm, task) = OpenDialog(report, current);
        vm.ReplaceChests = true;
        vm.ConfirmCommand.Execute(null);

        BsBuildConflictOptions options = await task;
        UnhostDialog();
        Assert.Equal("replace", options.ChunkConflict);
        Assert.Equal("replace", options.ChestConflict);
    }

    [AvaloniaFact]
    public async Task ConfirmCopyConflictsAsync_Cancel_ReturnsCurrentOptions()
    {
        BsBuildConflictOptions current = new() { ChunkConflict = "replace", ChestConflict = "skip" };
        CopyConflictReport report = new(new List<string>(), new List<string>(), "replace", "skip");
        var (vm, task) = OpenDialog(report, current);
        vm.CancelCommand.Execute(null);

        BsBuildConflictOptions options = await task;
        UnhostDialog();
        Assert.Equal("replace", options.ChunkConflict);
        Assert.Equal("skip", options.ChestConflict);
    }
}
