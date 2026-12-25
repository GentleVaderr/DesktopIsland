using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Core;

/// <summary>
/// Enforces WS_EX_NOACTIVATE discipline on an IslandWindow by default,
/// temporarily granting activation only while a registered text input holds focus.
/// </summary>
public sealed class FocusController : IDisposable
{
    private Window? _window;
    private HwndSource? _hwndSource;
    private nint _hwnd;
    private bool _disposed;

    public bool IsActivationAllowed { get; private set; }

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

    /// <summary>
    /// Skeleton helper for future modules (Notes, Calendar Quick-Add, Pet Naming)
    /// to opt a TextBoxBase into temporary activation.
    /// </summary>
    public void AttachTextInput(TextBoxBase textBox)
    {
        textBox.PreviewMouseLeftButtonDown += (_, _) => BeginTextInput(textBox);
        textBox.LostKeyboardFocus += (_, _) => EndTextInput();
        textBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                EndTextInput();
            }
        };
    }

    public void BeginTextInput(FrameworkElement inputElement)
    {
        if (_disposed || _hwnd == 0)
        {
            return;
        }

        IsActivationAllowed = true;
        NativeMethods.SetExStyleFlag(_hwnd, NativeMethods.WS_EX_NOACTIVATE, enabled: false);
        NativeMethods.SetForegroundWindow(_hwnd);
        inputElement.Focus();
        Keyboard.Focus(inputElement);
    }

    public void EndTextInput()
    {
        if (_disposed || _hwnd == 0)
        {
            return;
        }

        if (!IsActivationAllowed)
        {
            return;
        }

        IsActivationAllowed = false;

        if (_window is not null && _window.IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
        }

        NativeMethods.SetExStyleFlag(_hwnd, NativeMethods.WS_EX_NOACTIVATE, enabled: true);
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
            EndTextInput();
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
            _window.SourceInitialized -= OnSourceInitialized;
            _window.Deactivated -= OnWindowDeactivated;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        _hwnd = 0;
        IsActivationAllowed = false;
    }
}
