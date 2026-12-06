namespace WinNtf.Core.Tests;

public static class Program
{
    public static async Task<int> Main()
    {
        var tests = new (string Name, Func<Task> Run)[]
        {
            (nameof(NotificationNormalizerTests.NormalizeRejectsEmptyText), Sync(NotificationNormalizerTests.NormalizeRejectsEmptyText)),
            (nameof(NotificationNormalizerTests.NormalizeAppliesDefaults), Sync(NotificationNormalizerTests.NormalizeAppliesDefaults)),
            (nameof(NotificationNormalizerTests.NormalizeCleansMarkdownAndWhitespace), Sync(NotificationNormalizerTests.NormalizeCleansMarkdownAndWhitespace)),
            (nameof(NotificationNormalizerTests.NormalizePersistentDisablesAutoClose), Sync(NotificationNormalizerTests.NormalizePersistentDisablesAutoClose)),
            (nameof(NotificationNormalizerTests.NormalizeFillsRepoFromRequest), Sync(NotificationNormalizerTests.NormalizeFillsRepoFromRequest)),
            (nameof(NotificationNormalizerTests.NormalizeFallsBackToTitleForRepo), Sync(NotificationNormalizerTests.NormalizeFallsBackToTitleForRepo)),
            (nameof(NotificationNormalizerTests.NormalizeDefaultsRepoToWinNtf), Sync(NotificationNormalizerTests.NormalizeDefaultsRepoToWinNtf)),
            (nameof(AppConfigStoreTests.LoadOrCreateWritesDefaultConfig), Sync(AppConfigStoreTests.LoadOrCreateWritesDefaultConfig)),
            (nameof(AppConfigStoreTests.LoadOrCreateRejectsInvalidPort), Sync(AppConfigStoreTests.LoadOrCreateRejectsInvalidPort)),
            (nameof(AppConfigStoreTests.LoadOrCreateBackfillsNewTimingDefaults), Sync(AppConfigStoreTests.LoadOrCreateBackfillsNewTimingDefaults)),
            (nameof(AppConfigStoreTests.SaveRoundTripsNewFields), Sync(AppConfigStoreTests.SaveRoundTripsNewFields)),
            (nameof(AppConfigStoreTests.LoadOrCreateRejectsInvalidShrinkSeconds), Sync(AppConfigStoreTests.LoadOrCreateRejectsInvalidShrinkSeconds)),
            (nameof(AppConfigStoreTests.ValidateRejectsAnchorOutOfRange), Sync(AppConfigStoreTests.ValidateRejectsAnchorOutOfRange)),
            (nameof(RepoNameNormalizerTests.NormalizePrefersRepoOverTitle), Sync(RepoNameNormalizerTests.NormalizePrefersRepoOverTitle)),
            (nameof(RepoNameNormalizerTests.NormalizeStripsEmojiAndAgentPrefixes), Sync(RepoNameNormalizerTests.NormalizeStripsEmojiAndAgentPrefixes)),
            (nameof(RepoNameNormalizerTests.NormalizeFallsBackToWinNtf), Sync(RepoNameNormalizerTests.NormalizeFallsBackToWinNtf)),
            (nameof(RepoNameNormalizerTests.NormalizeKeyLowercases), Sync(RepoNameNormalizerTests.NormalizeKeyLowercases)),
            (nameof(DockStateStoreTests.FreshStoreRestsAsAutoEdgeBar), Sync(DockStateStoreTests.FreshStoreRestsAsAutoEdgeBar)),
            (nameof(DockStateStoreTests.NotifyAddsTempRowAndExpands), Sync(DockStateStoreTests.NotifyAddsTempRowAndExpands)),
            (nameof(DockStateStoreTests.TempRowCollapsesAndEdgeBarsPerTimer), Sync(DockStateStoreTests.TempRowCollapsesAndEdgeBarsPerTimer)),
            (nameof(DockStateStoreTests.SecondNotifyKeepsOneRowUntilItsOwnExpiry), Sync(DockStateStoreTests.SecondNotifyKeepsOneRowUntilItsOwnExpiry)),
            (nameof(DockStateStoreTests.NewSessionRowRegistersAndWakes), Sync(DockStateStoreTests.NewSessionRowRegistersAndWakes)),
            (nameof(DockStateStoreTests.SameRepoRootRowsKeepIndependentStates), Sync(DockStateStoreTests.SameRepoRootRowsKeepIndependentStates)),
            (nameof(DockStateStoreTests.HeartbeatRenewsLivenessWithoutReordering), Sync(DockStateStoreTests.HeartbeatRenewsLivenessWithoutReordering)),
            (nameof(DockStateStoreTests.HeartbeatDoesNotRestartShrinkTimer), Sync(DockStateStoreTests.HeartbeatDoesNotRestartShrinkTimer)),
            (nameof(DockStateStoreTests.WorkingKeepsCompactUntilClosed), Sync(DockStateStoreTests.WorkingKeepsCompactUntilClosed)),
            (nameof(DockStateStoreTests.IdleRowSurvivesUntilStaleOrClosed), Sync(DockStateStoreTests.IdleRowSurvivesUntilStaleOrClosed)),
            (nameof(DockStateStoreTests.SettledStatesHeartbeatWithoutKeepingDockExpanded), Sync(DockStateStoreTests.SettledStatesHeartbeatWithoutKeepingDockExpanded)),
            (nameof(DockStateStoreTests.StateChangeWakesAutoEdgeBar), Sync(DockStateStoreTests.StateChangeWakesAutoEdgeBar)),
            (nameof(DockStateStoreTests.ManualEdgeBarStaysUntilUserRestores), Sync(DockStateStoreTests.ManualEdgeBarStaysUntilUserRestores)),
            (nameof(DockStateStoreTests.EmptyExpandCollapsesPerTimer), Sync(DockStateStoreTests.EmptyExpandCollapsesPerTimer)),
            (nameof(DockStateStoreTests.NotifyWakesExistingRowsWithoutAddingRow), Sync(DockStateStoreTests.NotifyWakesExistingRowsWithoutAddingRow)),
            (nameof(DockStateStoreTests.SessionRowReplacesPendingTempRow), Sync(DockStateStoreTests.SessionRowReplacesPendingTempRow)),
            (nameof(DockStateStoreTests.LateSeqCannotReviveClosedSession), Sync(DockStateStoreTests.LateSeqCannotReviveClosedSession)),
            (nameof(DockStateStoreTests.DismissAllClearsRowsAndWatermarks), Sync(DockStateStoreTests.DismissAllClearsRowsAndWatermarks)),
            (nameof(DockStateStoreTests.RecordStateRejectsBlankRepoAndSession), Sync(DockStateStoreTests.RecordStateRejectsBlankRepoAndSession)),
            (nameof(DockStateStoreTests.UrgentRowsSortBeforeWorkingByRecency), Sync(DockStateStoreTests.UrgentRowsSortBeforeWorkingByRecency)),
            (nameof(DockStateStoreTests.AllSameRepoSessionsRemainVisible), Sync(DockStateStoreTests.AllSameRepoSessionsRemainVisible)),
            (nameof(DockStateStoreTests.NextTransitionAtUtcIsEarliestDeadline), Sync(DockStateStoreTests.NextTransitionAtUtcIsEarliestDeadline)),
            (nameof(DockStateStoreTests.ChildSessionReportsAreIgnored), Sync(DockStateStoreTests.ChildSessionReportsAreIgnored)),
            (nameof(DockStateStoreTests.UnknownStateRegistersRow), Sync(DockStateStoreTests.UnknownStateRegistersRow)),
            (nameof(DockStateStoreTests.ClosedForUnknownSessionDropsLateSeq), Sync(DockStateStoreTests.ClosedForUnknownSessionDropsLateSeq)),
            (nameof(DockStateStoreTests.UpdateConfigChangesStaleDeadline), Sync(DockStateStoreTests.UpdateConfigChangesStaleDeadline)),
            (nameof(DockStateStoreTests.NotifyFallsBackToWinNtfRepo), Sync(DockStateStoreTests.NotifyFallsBackToWinNtfRepo)),
            (nameof(DockStateStoreTests.EventLifetimeDoesNotOverflowWithMaxConfig), Sync(DockStateStoreTests.EventLifetimeDoesNotOverflowWithMaxConfig)),
            (nameof(DockPositionCalculatorTests.OrientationForMatchesEdge), Sync(DockPositionCalculatorTests.OrientationForMatchesEdge)),
            (nameof(DockPositionCalculatorTests.AnchorFromDefaultPositionMapsCorners), Sync(DockPositionCalculatorTests.AnchorFromDefaultPositionMapsCorners)),
            (nameof(DockPositionCalculatorTests.SnapToRightEdge), Sync(DockPositionCalculatorTests.SnapToRightEdge)),
            (nameof(DockPositionCalculatorTests.SnapToNegativeCoordinateLeftEdge), Sync(DockPositionCalculatorTests.SnapToNegativeCoordinateLeftEdge)),
            (nameof(DockPositionCalculatorTests.SnapToTopEdge), Sync(DockPositionCalculatorTests.SnapToTopEdge)),
            (nameof(DockPositionCalculatorTests.SnapClampsRatioToOne), Sync(DockPositionCalculatorTests.SnapClampsRatioToOne)),
            (nameof(DockPositionCalculatorTests.SnapRejectsEmptyMonitors), Sync(DockPositionCalculatorTests.SnapRejectsEmptyMonitors)),
            (nameof(DockPositionCalculatorTests.PlaceForAnchorResolvesMonitorByIdAndFallsBack), Sync(DockPositionCalculatorTests.PlaceForAnchorResolvesMonitorByIdAndFallsBack)),
            (nameof(DockPositionCalculatorTests.PlaceForAnchorFlushToEdge), Sync(DockPositionCalculatorTests.PlaceForAnchorFlushToEdge)),
            (nameof(DockPositionCalculatorTests.PlaceForAnchorClampsInsideWorkArea), Sync(DockPositionCalculatorTests.PlaceForAnchorClampsInsideWorkArea)),
            (nameof(DockPositionCalculatorTests.PlaceForAnchorBottomEdgeHorizontal), Sync(DockPositionCalculatorTests.PlaceForAnchorBottomEdgeHorizontal)),
            (nameof(LocalHttpServerTests.ConstructorRejectsNonLoopbackHost), LocalHttpServerTests.ConstructorRejectsNonLoopbackHost),
            (nameof(LocalHttpServerTests.HealthReturnsOk), LocalHttpServerTests.HealthReturnsOk),
            (nameof(LocalHttpServerTests.NotifyInvokesSinkWithNormalizedNotification), LocalHttpServerTests.NotifyInvokesSinkWithNormalizedNotification),
            (nameof(LocalHttpServerTests.NotifyRejectsEmptyText), LocalHttpServerTests.NotifyRejectsEmptyText),
            (nameof(LocalHttpServerTests.NotifyAcceptsLowercaseVariant), LocalHttpServerTests.NotifyAcceptsLowercaseVariant),
            (nameof(LocalHttpServerTests.NotifyAcceptsKebabCasePosition), LocalHttpServerTests.NotifyAcceptsKebabCasePosition),
            (nameof(LocalHttpServerTests.NotifyRejectsOversizedPayload), LocalHttpServerTests.NotifyRejectsOversizedPayload),
            (nameof(LocalHttpServerTests.NotifyRejectsShortBody), LocalHttpServerTests.NotifyRejectsShortBody),
            (nameof(LocalHttpServerTests.StateForwardsCaseInsensitiveStateToSink), LocalHttpServerTests.StateForwardsCaseInsensitiveStateToSink),
            (nameof(LocalHttpServerTests.StateAcceptsUnknownAndClosedValues), LocalHttpServerTests.StateAcceptsUnknownAndClosedValues),
            (nameof(LocalHttpServerTests.StateRejectsMissingRequiredFields), LocalHttpServerTests.StateRejectsMissingRequiredFields),
            (nameof(LocalHttpServerTests.StateRejectsInvalidStateValue), LocalHttpServerTests.StateRejectsInvalidStateValue),
            (nameof(LocalHttpServerTests.StateRejectsNumericAndCompoundStateValues), LocalHttpServerTests.StateRejectsNumericAndCompoundStateValues),
            (nameof(LocalHttpServerTests.StateRejectsBadJson), LocalHttpServerTests.StateRejectsBadJson),
            (nameof(LocalHttpServerTests.StateRejectsOversizedPayload), LocalHttpServerTests.StateRejectsOversizedPayload),
            (nameof(LocalHttpServerTests.OversizedRequestsRespondBeforeUploadCompletes), LocalHttpServerTests.OversizedRequestsRespondBeforeUploadCompletes),
            (nameof(DockEndToEndTests.StateEndpointValidatesAndAccepts), DockEndToEndTests.StateEndpointValidatesAndAccepts),
            (nameof(DockEndToEndTests.RepoNamesMergeIntoSessionRow), DockEndToEndTests.RepoNamesMergeIntoSessionRow),
            (nameof(DockEndToEndTests.LegacyNotifyTimerLifecycle), DockEndToEndTests.LegacyNotifyTimerLifecycle),
            (nameof(DockEndToEndTests.SameRepoTwoRootSessionsAndCloseOne), DockEndToEndTests.SameRepoTwoRootSessionsAndCloseOne),
            (nameof(DockEndToEndTests.HeartbeatKeepsRowAliveAndChangeWakesEdgeBar), DockEndToEndTests.HeartbeatKeepsRowAliveAndChangeWakesEdgeBar),
            (nameof(DockEndToEndTests.ClosedRemovesRowAndLateSeqIgnored), DockEndToEndTests.ClosedRemovesRowAndLateSeqIgnored),
            (nameof(DockEndToEndTests.ManualEdgeBarStaysAcrossActivity), DockEndToEndTests.ManualEdgeBarStaysAcrossActivity),
            (nameof(DockEndToEndTests.DismissAllClearsToEdgeBar), DockEndToEndTests.DismissAllClearsToEdgeBar),
            (nameof(DockVisualModelTests.EdgeBarStatusPrioritizesAlertOverWorkingAndNeutral), Sync(DockVisualModelTests.EdgeBarStatusPrioritizesAlertOverWorkingAndNeutral)),
            (nameof(DockVisualModelTests.CapsuleCornerRadiusDistinguishesMultiRowVerticalFromPills), Sync(DockVisualModelTests.CapsuleCornerRadiusDistinguishesMultiRowVerticalFromPills)),
            (nameof(DockVisualModelTests.RowTextOpacitySeparatesActiveSettledAndUnknownStates), Sync(DockVisualModelTests.RowTextOpacitySeparatesActiveSettledAndUnknownStates)),
            (nameof(DockVisualModelTests.WorkingTextWaveTravelsLeftToRightAndReturns), Sync(DockVisualModelTests.WorkingTextWaveTravelsLeftToRightAndReturns)),
            (nameof(DockVisualModelTests.SnapInterpolationClampsAndEasesMonotonically), Sync(DockVisualModelTests.SnapInterpolationClampsAndEasesMonotonically)),
        };

        var failures = 0;
        foreach (var test in tests)
        {
            try
            {
                await test.Run();
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception ex)
            {
                failures += 1;
                Console.Error.WriteLine($"FAIL {test.Name}: {ex}");
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static Func<Task> Sync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };
}
