using WinNtf.Core.Docking;

namespace WinNtf.Core.Tests;

internal static class DockVisualModelTests
{
    public static void EdgeBarStatusPrioritizesAlertOverWorkingAndNeutral()
    {
        TestAssert.Equal(EdgeBarStatus.Neutral, DockVisualModel.ResolveEdgeBarStatus([]));
        TestAssert.Equal(EdgeBarStatus.Neutral, DockVisualModel.ResolveEdgeBarStatus([Row(AgentSessionState.Idle), Row(AgentSessionState.Done), Row(AgentSessionState.Unknown)]));
        TestAssert.Equal(EdgeBarStatus.Working, DockVisualModel.ResolveEdgeBarStatus([Row(AgentSessionState.Idle), Row(AgentSessionState.Working)]));
        TestAssert.Equal(EdgeBarStatus.Alert, DockVisualModel.ResolveEdgeBarStatus([Row(AgentSessionState.Working), Row(AgentSessionState.Error)]));
        TestAssert.Equal(EdgeBarStatus.Alert, DockVisualModel.ResolveEdgeBarStatus([Row(AgentSessionState.Working), Row(AgentSessionState.Blocked)]));
    }

    public static void CapsuleCornerRadiusDistinguishesMultiRowVerticalFromPills()
    {
        TestAssert.Equal(15.0, DockVisualModel.CapsuleCornerRadius(vertical: true, expanded: true, rowCount: 3));
        TestAssert.Equal(13.0, DockVisualModel.CapsuleCornerRadius(vertical: true, expanded: false, rowCount: 3));
        TestAssert.Equal(19.0, DockVisualModel.CapsuleCornerRadius(vertical: true, expanded: true, rowCount: 1));
        TestAssert.Equal(19.0, DockVisualModel.CapsuleCornerRadius(vertical: false, expanded: true, rowCount: 4));
        TestAssert.Equal(17.0, DockVisualModel.CapsuleCornerRadius(vertical: false, expanded: false, rowCount: 4));
    }

    public static void RowTextOpacitySeparatesActiveSettledAndUnknownStates()
    {
        TestAssert.Equal(1.0, DockVisualModel.RowTextOpacity(AgentSessionState.Working));
        TestAssert.Equal(1.0, DockVisualModel.RowTextOpacity(AgentSessionState.Blocked));
        TestAssert.Equal(1.0, DockVisualModel.RowTextOpacity(AgentSessionState.Error));
        TestAssert.Equal(0.70, DockVisualModel.RowTextOpacity(AgentSessionState.Idle));
        TestAssert.Equal(0.70, DockVisualModel.RowTextOpacity(AgentSessionState.Done));
        TestAssert.Equal(0.50, DockVisualModel.RowTextOpacity(AgentSessionState.Unknown));
    }

    public static void WorkingTextWaveTravelsLeftToRightAndReturns()
    {
        var startLeft = DockVisualModel.SampleWorkingTextWave(elapsedMs: 0, charIndex: 0, charCount: 7);
        var startRight = DockVisualModel.SampleWorkingTextWave(elapsedMs: 0, charIndex: 6, charCount: 7);
        TestAssert.True(startLeft.Weight > startRight.Weight);

        var midLeft = DockVisualModel.SampleWorkingTextWave(elapsedMs: 3000, charIndex: 0, charCount: 7);
        var midRight = DockVisualModel.SampleWorkingTextWave(elapsedMs: 3000, charIndex: 6, charCount: 7);
        TestAssert.True(midRight.Weight > midLeft.Weight);

        var fullCycleLeft = DockVisualModel.SampleWorkingTextWave(elapsedMs: 6000, charIndex: 0, charCount: 7);
        TestAssert.True(Math.Abs(fullCycleLeft.Weight - startLeft.Weight) < 1e-6);

        var centerAtQuarter = DockVisualModel.SampleWorkingTextWave(elapsedMs: 1500, charIndex: 3, charCount: 7);
        TestAssert.True(centerAtQuarter.Scale > 1.13 && centerAtQuarter.Scale <= 1.15);
        TestAssert.True(centerAtQuarter.OffsetY < -0.60);
        TestAssert.True(centerAtQuarter.RainbowPosition >= 0.0 && centerAtQuarter.RainbowPosition <= 1.0);

        var singleChar = DockVisualModel.SampleWorkingTextWave(elapsedMs: 1500, charIndex: 0, charCount: 1);
        TestAssert.True(singleChar.Scale > 1.0);
    }

    public static void SnapInterpolationClampsAndEasesMonotonically()
    {
        TestAssert.Equal(100, DockVisualModel.InterpolatePosition(100, 200, -0.5));
        TestAssert.Equal(100, DockVisualModel.InterpolatePosition(100, 200, 0.0));
        TestAssert.Equal(200, DockVisualModel.InterpolatePosition(100, 200, 1.0));
        TestAssert.Equal(200, DockVisualModel.InterpolatePosition(100, 200, 1.5));

        var halfway = DockVisualModel.InterpolatePosition(100, 200, 0.5);
        TestAssert.True(halfway > 150 && halfway < 200);
    }

    private static AgentRowSnapshot Row(AgentSessionState state) =>
        new("repo", "repo", "s1", state, DateTimeOffset.UnixEpoch);
}
