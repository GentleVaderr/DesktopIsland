using DesktopIsland.Core;

namespace DesktopIsland.Modules;

public enum IslandModuleId
{
    MediaAudio,
    Clipboard,
    Notes,
    Pomodoro,
    Calendar,
    VirtualPet,
    Notifications
}

public sealed class IslandModuleTab : ObservableObject
{
    private bool _isSelected;

    public IslandModuleTab(IslandModuleId id, string label, string iconData)
    {
        Id = id;
        Label = label;
        IconData = iconData;
    }

    public IslandModuleId Id { get; }
    public string Label { get; }
    public string IconData { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
