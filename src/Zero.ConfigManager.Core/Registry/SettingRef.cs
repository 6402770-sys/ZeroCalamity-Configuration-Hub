namespace Zero.ConfigManager.Core.Registry;

/// <summary>Identifies one setting: mod internal name, config class name, setting key (dot path).</summary>
public readonly record struct SettingRef(string Mod, string Config, string Key)
{
    public override string ToString() => $"{Mod}/{Config}/{Key}";
}
