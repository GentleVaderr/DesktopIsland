using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Notes;

public sealed class NotesViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan AutoSaveDebounce = TimeSpan.FromMilliseconds(500);

    private readonly NotesService _notesService;
    private readonly IDebounceTimer _saveTimer;

    private NoteItem? _selectedNote;
    private string _editorContent = string.Empty;
    private bool _isRenaming;
    private string _renameText = string.Empty;
    private string _statusText = "Kaydedildi";
    private bool _isDirty;
    private bool _isLoadingContent;
    private bool _disposed;

    public NotesViewModel(NotesService notesService, Dispatcher dispatcher, IDebounceTimer? saveTimer = null)
    {
        _notesService = notesService;
        _saveTimer = saveTimer ?? new DispatcherDebounceTimer(dispatcher);

        SelectNoteCommand = new RelayCommand<string>(SelectNote);
        NewNoteCommand = new RelayCommand(CreateNewNote);
        StartRenameCommand = new RelayCommand(StartRename, () => SelectedNote is not null);
        ConfirmRenameCommand = new RelayCommand(ConfirmRename, () => SelectedNote is not null && IsRenaming);
        CancelRenameCommand = new RelayCommand(CancelRename);
        DeleteNoteCommand = new RelayCommand(DeleteSelectedNote, () => SelectedNote is not null);

        LoadNotes(ensureDefault: true);
    }

    public ObservableCollection<NoteItem> Notes { get; } = new();

    public ICommand SelectNoteCommand { get; }
    public ICommand NewNoteCommand { get; }
    public RelayCommand StartRenameCommand { get; }
    public RelayCommand ConfirmRenameCommand { get; }
    public ICommand CancelRenameCommand { get; }
    public RelayCommand DeleteNoteCommand { get; }

    public NoteItem? SelectedNote
    {
        get => _selectedNote;
        private set
        {
            if (SetProperty(ref _selectedNote, value))
            {
                OnPropertyChanged(nameof(HasSelectedNote));
                StartRenameCommand.RaiseCanExecuteChanged();
                ConfirmRenameCommand.RaiseCanExecuteChanged();
                DeleteNoteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedNote => SelectedNote is not null;

    public string EditorContent
    {
        get => _editorContent;
        set
        {
            if (!SetProperty(ref _editorContent, value) || _isLoadingContent || SelectedNote is null)
            {
                return;
            }

            _isDirty = true;
            StatusText = "Kaydediliyor...";
            _saveTimer.Start(AutoSaveDebounce, SaveSelectedNoteNow);
        }
    }

    public bool IsRenaming
    {
        get => _isRenaming;
        private set
        {
            if (SetProperty(ref _isRenaming, value))
            {
                ConfirmRenameCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string RenameText
    {
        get => _renameText;
        set => SetProperty(ref _renameText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public void FlushPendingSave()
    {
        if (_disposed)
        {
            return;
        }

        _saveTimer.Stop();
        if (_isDirty)
        {
            SaveSelectedNoteNow();
        }
    }

    private void LoadNotes(bool ensureDefault)
    {
        try
        {
            var files = _notesService.ListNotes();
            if (files.Count == 0 && ensureDefault)
            {
                var created = _notesService.CreateNote("Hızlı Not.md");
                files = new[] { created };
            }

            Notes.Clear();
            foreach (var file in files)
            {
                Notes.Add(new NoteItem(file.FileName, file.DisplayName));
            }

            if (Notes.Count > 0)
            {
                SelectNote(Notes[0].FileName);
            }
            else
            {
                ApplySelection(null);
            }
        }
        catch
        {
            StatusText = "Yüklenemedi";
        }
    }

    private void SelectNote(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        var target = Notes.FirstOrDefault(n => string.Equals(n.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        if (ReferenceEquals(target, SelectedNote))
        {
            return;
        }

        FlushPendingSave();
        IsRenaming = false;
        ApplySelection(target);
    }

    private void ApplySelection(NoteItem? item)
    {
        foreach (var note in Notes)
        {
            note.IsSelected = ReferenceEquals(note, item);
        }

        SelectedNote = item;
        _isDirty = false;
        _saveTimer.Stop();

        _isLoadingContent = true;
        try
        {
            EditorContent = item is not null ? _notesService.ReadNote(item.FileName) : string.Empty;
            StatusText = item is not null ? "Kaydedildi" : "Not yok";
        }
        catch
        {
            EditorContent = string.Empty;
            StatusText = "Okuma hatası";
        }
        finally
        {
            _isLoadingContent = false;
        }
    }

    private void CreateNewNote()
    {
        FlushPendingSave();
        IsRenaming = false;

        try
        {
            var created = _notesService.CreateNote();
            var item = new NoteItem(created.FileName, created.DisplayName);
            Notes.Insert(0, item);
            ApplySelection(item);
            StatusText = "Oluşturuldu";
        }
        catch
        {
            StatusText = "Oluşturulamadı";
        }
    }

    private void StartRename()
    {
        if (SelectedNote is null)
        {
            return;
        }

        RenameText = SelectedNote.DisplayName;
        IsRenaming = true;
    }

    private void ConfirmRename()
    {
        if (SelectedNote is null || !IsRenaming)
        {
            return;
        }

        FlushPendingSave();

        try
        {
            var updated = _notesService.RenameNote(SelectedNote.FileName, RenameText);
            SelectedNote.FileName = updated.FileName;
            SelectedNote.DisplayName = updated.DisplayName;
            IsRenaming = false;
            StatusText = "Yeniden adlandırıldı";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message.Length > 28 ? "Adlandırma hatası" : ex.Message;
        }
    }

    private void CancelRename()
    {
        IsRenaming = false;
    }

    private void DeleteSelectedNote()
    {
        if (SelectedNote is null)
        {
            return;
        }

        _saveTimer.Stop();
        _isDirty = false;
        IsRenaming = false;

        var current = SelectedNote;
        var index = Notes.IndexOf(current);

        try
        {
            _notesService.DeleteNote(current.FileName);
            Notes.Remove(current);

            if (Notes.Count > 0)
            {
                var nextIndex = Math.Clamp(index, 0, Notes.Count - 1);
                ApplySelection(Notes[nextIndex]);
            }
            else
            {
                ApplySelection(null);
            }
        }
        catch
        {
            StatusText = "Silinemedi";
        }
    }

    private void SaveSelectedNoteNow()
    {
        if (_disposed || !_isDirty || SelectedNote is null)
        {
            return;
        }

        try
        {
            _notesService.SaveNote(SelectedNote.FileName, _editorContent);
            _isDirty = false;
            StatusText = "Kaydedildi";
        }
        catch
        {
            StatusText = "Kayıt hatası";
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPendingSave();
        _disposed = true;
        _saveTimer.Dispose();
    }
}
