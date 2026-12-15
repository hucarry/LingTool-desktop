namespace ToolHub.App;

internal static class HubCompatibility
{
    public static readonly Version Current = typeof(HubCompatibility).Assembly.GetName().Version!;

    private static Version? Bound(string? value)
    {
        if (value is null) return null;
        if (!Version.TryParse(value, out var v)) throw new InvalidDataException($"无效的 ToolHub 版本 {value}");
        return new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    public static bool IsSupported(string? min, string? max)
    {
        var lower = Bound(min);
        var upper = Bound(max);
        if (lower != null && upper != null && lower > upper)
            throw new InvalidDataException("最低 ToolHub 版本不能高于最高版本。");
        return (lower == null || Current >= lower) && (upper == null || Current <= upper);
    }

    public static void Require(PluginManifest plugin)
    {
        if (!IsSupported(plugin.MinHubVersion, plugin.MaxHubVersion))
            throw new InvalidOperationException($"插件要求 ToolHub {plugin.MinHubVersion ?? "*"} – {plugin.MaxHubVersion ?? "*"}，当前版本 {Current.ToString(3)}。");
    }
}
