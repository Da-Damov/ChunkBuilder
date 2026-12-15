using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels;

/// <summary>Старый экран «Бэкапы» поверх Core BackupService / Journal.</summary>
public sealed class BackupViewModel : ViewModelBase
{
    private readonly BackupsViewModel inner;

    public BackupViewModel(BackupsViewModel inner)
    {
        this.inner = inner;
        inner.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is not null)
                OnPropertyChanged(args.PropertyName);
        };
    }

    public ObservableCollection<BackupRow> Backups => inner.Backups;
    public ObservableCollection<JournalRow> Journal => inner.Journal;

    public ICommand RefreshCommand => inner.RefreshCommand;
    public ICommand CreateBackupCommand => inner.CreateBackupCommand;
    public ICommand RestoreCommand => inner.RestoreCommand;
    public ICommand ViewJsonCommand => inner.ViewJsonCommand;

    public string WorldPath { get => inner.WorldPath; set => inner.WorldPath = value; }
    public BackupRow? SelectedBackup { get => inner.SelectedBackup; set => inner.SelectedBackup = value; }
    public string OperationJson => inner.OperationJson;
    public string Status => inner.Status;
    public bool IsBusy => inner.IsBusy;

    public void Refresh() => inner.Refresh();
}
