using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Отчёт по файлам после операции. Все поля приходят из Core через OperationReportUi.</summary>
public sealed class ReportDialogViewModel : ViewModelBase
{
    public ReportDialogViewModel(OperationReportUi report)
    {
        Report = report;
        CloseCommand = new RelayCommand(() => Closed?.Invoke());
    }

    public event Action? Closed;

    public OperationReportUi Report { get; }
    public ICommand CloseCommand { get; }

    public string Title => "Отчёт: " + Report.Title;
    public string SuccessText => Report.Success
        ? "Операция завершена (" + Report.StatusText + ")"
        : "Операция завершилась с ошибкой";
    public string BackupText => Report.BackupText;
    public string SummaryText => Report.Summary;
    public bool HasWarnings => Report.Warnings.Count > 0;
    public bool HasErrors => Report.Errors.Count > 0;
    public bool HasFiles => Report.Files.Count > 0;
}
