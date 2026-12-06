using System.Reflection;
using Microsoft.Win32;

namespace Wallback.Engine;

/// <summary>Adds or removes the current executable from the per-user Run key.</summary>
public static class StartupRegistrar
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WallbackEngine";
    private const string SilentArgument = "--silent";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The exact command Windows will run at sign-in, if any.</summary>
    public static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Builds the command Windows should run at sign-in.</summary>
    public static string BuildCommand(string? executablePath = null, bool silent = true)
    {
        var process = executablePath ?? Environment.ProcessPath;

        if (process == null)
        {
            throw new InvalidOperationException("The current executable path is unavailable.");
        }

        var suffix = silent ? " " + SilentArgument : string.Empty;

        // When launched as `dotnet Wallback.dll`, point the Run key at the dll.
        if (string.Equals(Path.GetFileNameWithoutExtension(process), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entry = Assembly.GetEntryAssembly()?.Location;
            if (!string.IsNullOrWhiteSpace(entry))
            {
                return $"\"{process}\" \"{entry}\"{suffix}";
            }
        }

        return $"\"{process}\"{suffix}";
    }

    public static void SetEnabled(bool enabled, string? executablePath = null, bool silent = true)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                return;
            }

            if (enabled)
            {
                key.SetValue(ValueName, BuildCommand(executablePath, silent), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Registry policies can block this; the toggle simply stays off.
        }
    }
}
