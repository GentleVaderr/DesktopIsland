using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Core;

/// <summary>
/// Enforces WS_EX_NOACTIVATE discipline on an IslandWindow by default,
/// temporarily granting activation and locking the island open only while a text input holds focus.
/// </summary>
public sealed class FocusController : IDisposable
{
    private readonly MouseButtonEventHandler _previewMouseDownHandler;
    private Window? _window;
    private HwndSource? _hwndSource;
    private nint _hwnd;
    private nint _previousForegroundHwnd;
    private bool _disposed;

    public FocusController()
    {
        _previewMouseDownHandler = OnWindowPreviewMouseLeftButtonDown;
    }

    public bool IsActivationAllowed { get; private set; }

    public event Action<bool>? TextInputActiveChanged;
    public event Action? CollapseRequested;

    public void Attach(Window window)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FocusController));
        }

        if (_window is not null)
        {
            throw new InvalidOperationException("FocusController is already attached to a window.");
        }

        _window = window;
        _window.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, _previewMouseDownHandler, handledEventsToo: true);
        _window.PreviewKeyDown += OnWindowPreviewKeyDown;
        _window.LostKeyboardFocus += OnWindowLostKeyboardFocus;
        _window.Deactivated += OnWindowDeactivated;
        _window.Closed += OnWindowClosed;

        var helper = new WindowInteropHelper(window);
        if (helper.Handle != 0)
        {
            InitializeHandle(helper.Handle);
        }
        else
        {
            _window.SourceInitialized += OnSourceInitialized;
        }
    }

    public void BeginTextInput(FrameworkElement inputElement)
    {
        if (_disposed || _hwnd == 0)
        {
            return;
        }

        var wasAllowed = IsActivationAllowed;
        if (!wasAllowed)
        {
            var foreground = NativeMethods.GetForegroundWindow();
            _previousForegroundHwnd = foreground != _hwnd ? foreground : 0;
            IsActivationAllowed = true;
            NativeMethods.SetExStyleFlag(_hwnd, NativeMethods.WS_EX_NOACTIVATE, enabled: false);
            TextInputActiveChanged?.Invoke(true);
        }

        NativeMethods.SetForegroundWindow(_hwnd);
        _window?.Activate();
        inputElement.Focus();
        Keyboard.Focus(inputElement);
    }

    public void EndTextInput(bool requestCollapse = false, bool restorePreviousForeground = false)
    {
        if (_disposed || _hwnd == 0 || !IsActivationAllowed)
        {
            return;
        }

        IsActivationAllowed = false;

        if (_window is not null && _window.IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
        }

        NativeMethods.SetExStyleFlag(_hwnd, NativeMethods.WS_EX_NOACTIVATE, enabled: true);

        var previous = _previousForegroundHwnd;
        _previousForegroundHwnd = 0;

        TextInputActiveChanged?.Invoke(false);

        if (requestCollapse)
        {
            CollapseRequested?.Invoke();
        }

        if (restorePreviousForeground && previous != 0 && previous != _hwnd && NativeMethods.IsWindowVisible(previous))
        {
            NativeMethods.SetForegroundWindow(previous);
        }
    }

    private void OnWindowPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var textBox = FindAncestorTextBox(e.OriginalSource as DependencyObject);
        if (textBox is not null)
        {
            BeginTextInput(textBox);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_disposed || !IsActivationAllowed)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EndTextInput(requestCollapse: true, restorePreviousForeground: true);
        }
    }

    private void OnWindowLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_disposed || !IsActivationAllowed)
        {
            return;
        }

        // Release activation when the active TextBox itself is hidden or disabled (e.g. inline rename / Quick-Add closed).
        if (e.OldFocus is TextBoxBase oldBox
            && (!oldBox.IsVisible || !oldBox.IsEnabled)
            && e.NewFocus is not TextBoxBase)
        {
            EndTextInput(requestCollapse: false);
        }
    }

    private static TextBoxBase? FindAncestorTextBox(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TextBoxBase textBox && textBox.IsEnabled && textBox.Focusable)
            {
                return textBox;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        _window.SourceInitialized -= OnSourceInitialized;
        var handle = new WindowInteropHelper(_window).Handle;
        InitializeHandle(handle);
    }

    private void InitializeHandle(nint handle)
    {
        if (handle == 0 || _disposed)
        {
            return;
        }

        _hwnd = handle;
        NativeMethods.SetExStyleFlag(
            _hwnd,
            NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW,
            enabled: true);

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE && !IsActivationAllowed)
        {
            handled = true;
            return (nint)NativeMethods.MA_NOACTIVATE;
        }

        return 0;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (IsActivationAllowed)
        {
            EndTextInput(requestCollapse: true, restorePreviousForeground: false);
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        if (_window is not null)
        {
            _window.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, _previewMouseDownHandler);
            _window.PreviewKeyDown -= OnWindowPreviewKeyDown;
            _window.LostKeyboardFocus -= OnWindowLostKeyboardFocus;
            _window.SourceInitialized -= OnSourceInitialized;
            _window.Deactivated -= OnWindowDeactivated;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        _hwnd = 0;
        _previousForegroundHwnd = 0;
        IsActivationAllowed = false;
    }
}
