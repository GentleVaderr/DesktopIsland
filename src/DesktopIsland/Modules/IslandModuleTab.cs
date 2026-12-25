using DesktopIsland.Core;

namespace DesktopIsland.Modules;

public enum IslandModuleId
{
    MediaAudio,
    Clipboard
}

public sealed class IslandModuleTab : ObservableObject
{
    private bool _isSelected;

    public IslandModuleTab(IslandModuleId id, string label)
    {
        Id = id;
        Label = label;
    }

    public IslandModuleId Id { get; }
    public string Label { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
