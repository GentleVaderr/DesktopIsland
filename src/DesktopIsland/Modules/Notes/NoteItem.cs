using DesktopIsland.Core;

namespace DesktopIsland.Modules.Notes;

public sealed class NoteItem : ObservableObject
{
    private string _fileName;
    private string _displayName;
    private bool _isSelected;

    public NoteItem(string fileName, string displayName)
    {
        _fileName = fileName;
        _displayName = displayName;
    }

    public string FileName
    {
        get => _fileName;
        set => SetProperty(ref _fileName, value);
    }

    public string DisplayName
    {
        get => _displayName;
        set => SetProperty(ref _displayName, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
