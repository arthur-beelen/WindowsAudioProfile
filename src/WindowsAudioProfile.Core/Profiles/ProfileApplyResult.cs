namespace WindowsAudioProfile.Core.Profiles;

/// <summary>Outcome of applying one individual setting within a profile.</summary>
/// <param name="Setting">Display name, e.g. "Volume".</param>
/// <param name="Success">Whether the setting was applied successfully.</param>
/// <param name="Detail">Human-readable detail: the value applied, or the error message.</param>
public sealed record SettingResult(string Setting, bool Success, string Detail);

/// <summary>Aggregated outcome of applying a whole profile.</summary>
public sealed record ProfileApplyResult(string ProfileName, IReadOnlyList<SettingResult> Results)
{
    /// <summary>True if every applied setting succeeded.</summary>
    public bool AllSucceeded => Results.All(r => r.Success);

    /// <summary>True if no settings were enabled at all (nothing to do).</summary>
    public bool IsEmpty => Results.Count == 0;
}
