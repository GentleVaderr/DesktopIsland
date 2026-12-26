using System.Diagnostics;
using System.IO;
using DesktopIsland.Core;
using Microsoft.Win32;

namespace DesktopIsland.Services;

public interface IStartupRegistryStore
{
    string? ReadValue(string subKeyPath, string valueName);
    void WriteValue(string subKeyPath, string valueName, string value);
    void DeleteValue(string subKeyPath, string valueName);
}

public sealed class WindowsStartupRegistryStore : IStartupRegistryStore
{
    public string? ReadValue(string subKeyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public void WriteValue(string subKeyPath, string valueName, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Registry key could not be opened: HKCU\\{subKeyPath}");
        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    public void DeleteValue(string subKeyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

/// <summary>
/// Manages per-user Windows auto-start via HKCU\Software\Microsoft\Windows\CurrentVersion\Run
/// without requiring administrator privileges.
/// </summary>
public sealed class StartupService
{
    public const string DefaultRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "DesktopIsland";

    private readonly string _runSubKeyPath;
    private readonly string _valueName;
    private readonly Func<string?> _processPathProvider;
    private readonly IStartupRegistryStore _registryStore;

    public StartupService(
        string? runSubKeyPath = null,
        string? valueName = null,
        Func<string?>? processPathProvider = null,
        IStartupRegistryStore? registryStore = null)
    {
        _runSubKeyPath = string.IsNullOrWhiteSpace(runSubKeyPath) ? DefaultRunSubKeyPath : runSubKeyPath;
        _valueName = string.IsNullOrWhiteSpace(valueName) ? DefaultValueName : valueName;
        _processPathProvider = processPathProvider ?? (() => Environment.ProcessPath);
        _registryStore = registryStore ?? new WindowsStartupRegistryStore();
    }

    public string? ResolveExecutablePath()
    {
        var path = _processPathProvider();
        if (string.IsNullOrWhiteSpace(path))
        {
            var candidate = Path.Combine(AppContext.BaseDirectory, "DesktopIsland.exe");
            path = File.Exists(candidate) ? candidate : null;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    public static string FormatLaunchCommand(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath.Trim().Trim('"'));
        return $"\"{fullPath}\"";
    }

    public static string? ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var trimmed = command.Trim();
        string rawPath;
        if (trimmed.StartsWith('"'))
        {
            var closing = trimmed.IndexOf('"', 1);
            rawPath = closing > 1 ? trimmed[1..closing] : trimmed.Trim('"');
        }
        else
        {
            var exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex >= 0)
            {
                rawPath = trimmed[..(exeIndex + 4)];
            }
            else
            {
                var firstSpace = trimmed.IndexOf(' ');
                rawPath = firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
            }
        }

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(rawPath.Trim());
        }
        catch
        {
            return rawPath.Trim();
        }
    }

    public string? GetRegisteredCommand()
    {
        try
        {
            return _registryStore.ReadValue(_runSubKeyPath, _valueName);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[StartupService] Registry read failed: {ex.Message}");
            return null;
        }
    }

    public bool IsEnabled()
    {
        var registered = ExtractExecutablePath(GetRegisteredCommand());
        if (string.IsNullOrWhiteSpace(registered))
        {
            return false;
        }

        var current = ResolveExecutablePath();
        if (string.IsNullOrWhiteSpace(current))
        {
            return true;
        }

        return string.Equals(registered, current, StringComparison.OrdinalIgnoreCase);
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            if (enabled)
            {
                var exePath = ResolveExecutablePath();
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return false;
                }

                _registryStore.WriteValue(_runSubKeyPath, _valueName, FormatLaunchCommand(exePath));
                return true;
            }
            else
            {
                _registryStore.DeleteValue(_runSubKeyPath, _valueName);
                return true;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("StartupService", ex);
            return false;
        }
    }
}
