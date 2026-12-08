using System.Runtime.Versioning;

namespace Zero.ConfigManager.Core.Discovery;

public enum RegistryRoot { CurrentUser, LocalMachine }

/// <summary>Reads string values from the Windows registry; abstracted so discovery can be tested with fakes.</summary>
public interface IRegistryReader
{
    string? GetString(RegistryRoot root, string subKey, string valueName);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryReader : IRegistryReader
{
    public string? GetString(RegistryRoot root, string subKey, string valueName)
    {
        try
        {
            using var key = (root == RegistryRoot.CurrentUser ? Microsoft.Win32.Registry.CurrentUser : Microsoft.Win32.Registry.LocalMachine).OpenSubKey(subKey);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
