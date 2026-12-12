using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Autostart via <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>. Knows nothing about WPF.
/// </summary>
/// <remarks>
/// Task Manager's "Disable" does not delete the Run entry; it writes a binary value with the same name to
/// <c>...\Explorer\StartupApproved\Run</c> whose first byte is odd when disabled. A missing value counts as
/// enabled. So <see cref="IsEnabled"/> checks both keys, and <see cref="Enable"/> clears that value.
/// </remarks>
public sealed class AutostartService : IAutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "DynamicIsland";

    private readonly ILogger<AutostartService> _logger;
    private readonly string? _exePath = Environment.ProcessPath;

    public AutostartService(ILogger<AutostartService> logger) => _logger = logger;

    public bool IsEnabled
    {
        get
        {
            try
            {
                if (_exePath is null)
                    return false;

                using (var run = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                {
                    // A stale path (e.g. the exe was moved) does not count: clicking the item then rewrites it.
                    if (run?.GetValue(ValueName) is not string command
                        || !string.Equals(command.Trim().Trim('"'), _exePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath);
                return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read the autostart state");
                return false;
            }
        }
    }

    public void Enable()
    {
        if (_exePath is null)
        {
            _logger.LogWarning("Cannot enable autostart: the process path is unknown");
            return;
        }

        try
        {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                run.SetValue(ValueName, $"\"{_exePath}\"", RegistryValueKind.String);

            DeleteStartupApproved(); // missing value = enabled
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enable autostart");
        }
    }

    public void Disable()
    {
        try
        {
            using (var run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true))
                run?.DeleteValue(ValueName, throwOnMissingValue: false);

            DeleteStartupApproved();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to disable autostart");
        }
    }

    private static void DeleteStartupApproved()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
