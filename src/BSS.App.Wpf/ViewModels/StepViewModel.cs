using System.Globalization;
using BSS.SequenceEngine.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BSS.App.Wpf.ViewModels;

/// <summary>One row of the table. The status is set by the technician.</summary>
public sealed partial class StepViewModel(SequenceStep step) : ObservableObject
{
    [ObservableProperty]
    private StepStatus _status;

    public string StepId => step.StepId;
    public int Order => step.Order;
    public string Stage => step.State;
    public string Name => step.Name;
    public string RailNet => step.RailNet;

    public string ExpectedVoltage { get; } = FormatVoltage(step.Checks);

    /// <summary>Ignores case and Vietnamese accents, so "nguon" finds "Nguồn".</summary>
    public bool Matches(string filter)
    {
        var text = FoldD(filter.Trim());
        return text.Length == 0
            || new[] { StepId, Stage, Name, RailNet }.Any(field => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
                FoldD(field), text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    // đ is a letter of its own, not a d with an accent, so IgnoreNonSpace does not cover it.
    private static string FoldD(string text) => text.Replace('đ', 'd').Replace('Đ', 'D');

    private static string FormatVoltage(IReadOnlyDictionary<string, SequenceCheck> checks)
    {
        var voltages = checks
            .Where(check => check.Key.StartsWith("voltage", StringComparison.OrdinalIgnoreCase))
            .Select(check => FormatLimits(check.Value))
            .Where(text => text.Length > 0)
            .ToList();
        return voltages.Count > 0 ? string.Join("; ", voltages) : "—";
    }

    private static string FormatLimits(SequenceCheck check)
    {
        var unit = check.Unit ?? "V";
        var range = (check.Min, check.Max) switch
        {
            ({ } min, { } max) => $"{Number(min)} – {Number(max)} {unit}",
            ({ } min, null) => $"≥ {Number(min)} {unit}",
            (null, { } max) => $"≤ {Number(max)} {unit}",
            _ => string.Empty,
        };
        if (check.Nominal is not { } nominal)
            return range;
        return range.Length > 0 ? $"{Number(nominal)} {unit} ({range})" : $"{Number(nominal)} {unit}";
    }

    // Same decimal point as the YAML files and the usual schematic notation, whatever the Windows language.
    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
