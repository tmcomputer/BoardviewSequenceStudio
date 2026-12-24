namespace BSS.Core.Models;

public sealed class CanonicalBoard
{
    public string BoardName { get; init; } = string.Empty;
    public string SourceFormat { get; init; } = string.Empty;
    public int LayerCount { get; init; } = 2;
    public List<BoardNet> Nets { get; init; } = [];
    public List<BoardComponent> Components { get; init; } = [];
    public List<BoardPin> Pins { get; init; } = [];
    public Dictionary<string, BoardNet> NetsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void RebuildIndex()
    {
        NetsByName.Clear();
        foreach (var net in Nets)
            if (!string.IsNullOrWhiteSpace(net.Name)) NetsByName[net.Name] = net;
    }

    /// <summary>Names must be equal apart from case and surrounding spaces. Needs <see cref="RebuildIndex"/> first.</summary>
    public BoardNet? FindNet(string name) => NetsByName.GetValueOrDefault(name.Trim());
}
public sealed record BoardNet(string Name, List<BoardPin> Pins);
public sealed record BoardComponent(string RefDes, string? Footprint, double X, double Y, string Side, List<BoardPin> Pins);
public sealed record BoardPin(string ComponentRefDes, string PinNumber, string NetName, double X, double Y, string Side);
public sealed record ParseResult<T>(bool IsSuccess, T? Value, string? ErrorCode, string? ErrorMessage, List<string> Warnings)
{
    public static ParseResult<T> Success(T value, List<string>? warnings = null) => new(true, value, null, null, warnings ?? []);
    public static ParseResult<T> Fail(string code, string msg, List<string>? warnings = null) => new(false, default, code, msg, warnings ?? []);
}
