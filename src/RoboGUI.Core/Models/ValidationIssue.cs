using RoboGUI.Core.Localization;

namespace RoboGUI.Core.Models;

public enum IssueSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>预检或参数校验发现的问题。</summary>
public sealed record ValidationIssue(IssueSeverity Severity, string Message, string? Detail = null)
{
    public string SeverityText => Severity switch
    {
        IssueSeverity.Error => Loc.Get("Severity.Error"),
        IssueSeverity.Warning => Loc.Get("Severity.Warning"),
        _ => Loc.Get("Severity.Info"),
    };

    public static ValidationIssue Error(string message, string? detail = null) => new(IssueSeverity.Error, message, detail);

    public static ValidationIssue Warning(string message, string? detail = null) => new(IssueSeverity.Warning, message, detail);

    public static ValidationIssue Info(string message, string? detail = null) => new(IssueSeverity.Info, message, detail);

    public override string ToString() => Detail is null ? Message : $"{Message} — {Detail}";
}
