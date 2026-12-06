namespace WinNtf.Core.Docking;

public enum EdgeBarStatus
{
    Neutral = 0,
    Working = 1,
    Alert = 2
}

public readonly record struct WaveCharacterSample(
    double Weight,
    double Scale,
    double OffsetY,
    double RainbowPosition);

/// <summary>
/// Pure visual calculations shared by the Floating Dock UI: edge-bar status aggregation,
/// capsule corner geometry, state text contrast, working rainbow wave sampling, and snap easing.
/// </summary>
public static class DockVisualModel
{
    public const double WaveHalfCycleMs = 3000.0;
    public const double WaveFullCycleMs = WaveHalfCycleMs * 2.0;
    private const double WaveSigma = 0.24;
    private const double MaxScaleDelta = 0.14;
    private const double MaxLiftPx = 0.65;

    public static EdgeBarStatus ResolveEdgeBarStatus(IReadOnlyList<AgentRowSnapshot> rows)
    {
        var hasWorking = false;
        for (var i = 0; i < rows.Count; i++)
        {
            var state = rows[i].State;
            if (state is AgentSessionState.Error or AgentSessionState.Blocked)
            {
                return EdgeBarStatus.Alert;
            }

            if (state == AgentSessionState.Working)
            {
                hasWorking = true;
            }
        }

        return hasWorking ? EdgeBarStatus.Working : EdgeBarStatus.Neutral;
    }

    public static double CapsuleCornerRadius(bool vertical, bool expanded, int rowCount)
    {
        if (vertical && rowCount > 1)
        {
            return expanded ? 15.0 : 13.0;
        }

        return expanded ? 19.0 : 17.0;
    }

    public static double RowTextOpacity(AgentSessionState state) => state switch
    {
        AgentSessionState.Working or AgentSessionState.Blocked or AgentSessionState.Error => 1.0,
        AgentSessionState.Idle or AgentSessionState.Done => 0.70,
        _ => 0.50
    };

    public static WaveCharacterSample SampleWorkingTextWave(double elapsedMs, int charIndex, int charCount)
    {
        var normalizedElapsed = elapsedMs % WaveFullCycleMs;
        if (normalizedElapsed < 0)
        {
            normalizedElapsed += WaveFullCycleMs;
        }

        var phase = normalizedElapsed / WaveHalfCycleMs; // 0..2
        var raw = phase <= 1.0 ? phase : 2.0 - phase;    // 0..1..0
        var eased = 0.5 - 0.5 * Math.Cos(raw * Math.PI);
        var peak = -0.18 + eased * 1.36;

        var u = charCount > 1 ? (double)charIndex / (charCount - 1) : 0.5;
        var dist = u - peak;
        var weight = Math.Exp(-(dist * dist) / (2.0 * WaveSigma * WaveSigma));

        var scale = 1.0 + MaxScaleDelta * weight;
        var offsetY = -MaxLiftPx * weight;
        var rainbowPos = Math.Clamp(0.5 + dist / (WaveSigma * 2.8), 0.0, 1.0);

        return new WaveCharacterSample(weight, scale, offsetY, rainbowPos);
    }

    public static int InterpolatePosition(int from, int to, double progress)
    {
        var t = Math.Clamp(progress, 0.0, 1.0);
        var eased = 1.0 - Math.Pow(1.0 - t, 3.0);
        return (int)Math.Round(from + (to - from) * eased);
    }
}
