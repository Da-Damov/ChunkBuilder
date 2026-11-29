using System.Windows.Input;
using ChunkBuilder.Models;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Отчёт по файлам после операции.</summary>
public sealed class ReportDialogViewModel : ViewModelBase
{
    public ReportDialogViewModel(OperationReport report)
    {
        Report = report;
        CloseCommand = new RelayCommand(() => Closed?.Invoke());
    }

    public event Action? Closed;

    public OperationReport Report { get; }
    public ICommand CloseCommand { get; }

    public string Title => "Отчёт: " + Report.Plan.Description;

    public string SuccessText => Report.Success ? "Операция завершена" : "Операция завершилась с ошибкой";

    public string BackupText => string.IsNullOrWhiteSpace(Report.BackupPath)
        ? "Путь бэкапа: —"
        : "Путь бэкапа: " + Report.BackupPath;

    public bool HasWarnings => Report.Warnings.Count > 0;
    public bool HasFiles => Report.Files.Count > 0;
}
