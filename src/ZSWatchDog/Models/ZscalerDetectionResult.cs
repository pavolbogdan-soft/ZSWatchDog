namespace ZSWatchDog.Models;

/// <summary>Result of one Zscaler state evaluation.</summary>
/// <param name="Status">Evaluated traffic-light state.</param>
/// <param name="Reasons">Human readable indicators that led to the state.</param>
public sealed record ZscalerDetectionResult(ZscalerStatus Status, IReadOnlyList<string> Reasons)
{
    public string Description => Status switch
    {
        ZscalerStatus.Red => "Červená: Zscaler tunel aktívny",
        ZscalerStatus.Yellow => "Žltá: Zscaler čiastočne aktívny",
        _ => "Zelená: Zscaler neaktívny",
    };
}
