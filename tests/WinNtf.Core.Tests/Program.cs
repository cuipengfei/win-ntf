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
            (nameof(AppConfigStoreTests.LoadOrCreateWritesDefaultConfig), Sync(AppConfigStoreTests.LoadOrCreateWritesDefaultConfig)),
            (nameof(AppConfigStoreTests.LoadOrCreateRejectsInvalidPort), Sync(AppConfigStoreTests.LoadOrCreateRejectsInvalidPort)),
            (nameof(AppConfigStoreTests.LoadOrCreateRejectsInvalidMaxVisible), Sync(AppConfigStoreTests.LoadOrCreateRejectsInvalidMaxVisible)),
            (nameof(NotificationNormalizerTests.NormalizeFillsRepoFromRequest), Sync(NotificationNormalizerTests.NormalizeFillsRepoFromRequest)),
            (nameof(NotificationNormalizerTests.NormalizeFallsBackToTitleForRepo), Sync(NotificationNormalizerTests.NormalizeFallsBackToTitleForRepo)),
            (nameof(NotificationNormalizerTests.NormalizeDefaultsRepoToWinNtf), Sync(NotificationNormalizerTests.NormalizeDefaultsRepoToWinNtf)),
            (nameof(AppConfigStoreTests.LoadOrCreateBackfillsNewTimingDefaults), Sync(AppConfigStoreTests.LoadOrCreateBackfillsNewTimingDefaults)),
            (nameof(AppConfigStoreTests.SaveRoundTripsNewFields), Sync(AppConfigStoreTests.SaveRoundTripsNewFields)),
            (nameof(AppConfigStoreTests.LoadOrCreateRejectsInvalidShrinkSeconds), Sync(AppConfigStoreTests.LoadOrCreateRejectsInvalidShrinkSeconds)),
            (nameof(AppConfigStoreTests.ValidateRejectsAnchorOutOfRange), Sync(AppConfigStoreTests.ValidateRejectsAnchorOutOfRange)),
            (nameof(RepoNameNormalizerTests.NormalizePrefersRepoOverTitle), Sync(RepoNameNormalizerTests.NormalizePrefersRepoOverTitle)),
            (nameof(RepoNameNormalizerTests.NormalizeStripsEmojiAndAgentPrefixes), Sync(RepoNameNormalizerTests.NormalizeStripsEmojiAndAgentPrefixes)),
            (nameof(RepoNameNormalizerTests.NormalizeFallsBackToWinNtf), Sync(RepoNameNormalizerTests.NormalizeFallsBackToWinNtf)),
            (nameof(RepoNameNormalizerTests.NormalizeKeyLowercases), Sync(RepoNameNormalizerTests.NormalizeKeyLowercases)),
            (nameof(RepoVisualResolverTests.ComputeHashMatchesFnvSpec), Sync(RepoVisualResolverTests.ComputeHashMatchesFnvSpec)),
            (nameof(RepoVisualResolverTests.ResolveMapsIconByHashModulo), Sync(RepoVisualResolverTests.ResolveMapsIconByHashModulo)),
            (nameof(RepoVisualResolverTests.ResolveIsDeterministicForSameKey), Sync(RepoVisualResolverTests.ResolveIsDeterministicForSameKey)),
            (nameof(RepoVisualResolverTests.OverrideAppliesIconAndColor), Sync(RepoVisualResolverTests.OverrideAppliesIconAndColor)),
            (nameof(RepoVisualResolverTests.OverrideMatchesKeyCaseInsensitive), Sync(RepoVisualResolverTests.OverrideMatchesKeyCaseInsensitive)),
            (nameof(RepoVisualResolverTests.OverrideRejectsInvalidIconAndColor), Sync(RepoVisualResolverTests.OverrideRejectsInvalidIconAndColor)),
            (nameof(DockStateStoreTests.RecordNotificationAddsBadgeAndExpands), Sync(DockStateStoreTests.RecordNotificationAddsBadgeAndExpands)),
            (nameof(DockStateStoreTests.NotificationEventsExpireIndependently), Sync(DockStateStoreTests.NotificationEventsExpireIndependently)),
            (nameof(DockStateStoreTests.ExpandedShrinksToCompactAndReexpandsOnNewEvent), Sync(DockStateStoreTests.ExpandedShrinksToCompactAndReexpandsOnNewEvent)),
            (nameof(DockStateStoreTests.EdgeBarKeepsTickingAndHidesWhenEmpty), Sync(DockStateStoreTests.EdgeBarKeepsTickingAndHidesWhenEmpty)),
            (nameof(DockStateStoreTests.BlockedAddsBadgeAndHeartbeatsDoNotDoubleCount), Sync(DockStateStoreTests.BlockedAddsBadgeAndHeartbeatsDoNotDoubleCount)),
            (nameof(DockStateStoreTests.DoneAddsBadgeThenHidesAfterRetention), Sync(DockStateStoreTests.DoneAddsBadgeThenHidesAfterRetention)),
            (nameof(DockStateStoreTests.WorkingKeepsVisibleWithoutBadgeUntilStale), Sync(DockStateStoreTests.WorkingKeepsVisibleWithoutBadgeUntilStale)),
            (nameof(DockStateStoreTests.StaleSeqReportsAreDropped), Sync(DockStateStoreTests.StaleSeqReportsAreDropped)),
            (nameof(DockStateStoreTests.LateWorkingAfterIdleRemainsHidden), Sync(DockStateStoreTests.LateWorkingAfterIdleRemainsHidden)),
            (nameof(DockStateStoreTests.LateWorkingAfterDoneBadgeExpiryIsDropped), Sync(DockStateStoreTests.LateWorkingAfterDoneBadgeExpiryIsDropped)),
            (nameof(DockStateStoreTests.DismissAllClearsSeqHighWaterMarks), Sync(DockStateStoreTests.DismissAllClearsSeqHighWaterMarks)),
            (nameof(DockStateStoreTests.EventLifetimeDoesNotOverflowWithMaxConfig), Sync(DockStateStoreTests.EventLifetimeDoesNotOverflowWithMaxConfig)),
            (nameof(DockStateStoreTests.RootSessionStatesListNonIdleRootsByPriority), Sync(DockStateStoreTests.RootSessionStatesListNonIdleRootsByPriority)),
            (nameof(DockStateStoreTests.ChildSessionDoesNotAddBadge), Sync(DockStateStoreTests.ChildSessionDoesNotAddBadge)),
            (nameof(DockStateStoreTests.RootIdleCascadesToChildren), Sync(DockStateStoreTests.RootIdleCascadesToChildren)),
            (nameof(DockStateStoreTests.RecordStateRejectsBlankRepoAndSession), Sync(DockStateStoreTests.RecordStateRejectsBlankRepoAndSession)),
            (nameof(DockStateStoreTests.UrgentReposSortBeforeWorking), Sync(DockStateStoreTests.UrgentReposSortBeforeWorking)),
            (nameof(DockStateStoreTests.SameGroupSortsByLastActiveDescThenRepoKey), Sync(DockStateStoreTests.SameGroupSortsByLastActiveDescThenRepoKey)),
            (nameof(DockStateStoreTests.MaxVisibleCapsAndPromotesAfterExpiry), Sync(DockStateStoreTests.MaxVisibleCapsAndPromotesAfterExpiry)),
            (nameof(DockStateStoreTests.NextTransitionAtUtcIsEarliestDeadline), Sync(DockStateStoreTests.NextTransitionAtUtcIsEarliestDeadline)),
            (nameof(DockStateStoreTests.DismissAllClearsAndHides), Sync(DockStateStoreTests.DismissAllClearsAndHides)),
            (nameof(DockStateStoreTests.CollapseWithNoActiveStaysHidden), Sync(DockStateStoreTests.CollapseWithNoActiveStaysHidden)),
            (nameof(DockStateStoreTests.UpdateConfigChangesMaxVisible), Sync(DockStateStoreTests.UpdateConfigChangesMaxVisible)),
            (nameof(DockStateStoreTests.RecordNotificationFallsBackToWinNtfRepo), Sync(DockStateStoreTests.RecordNotificationFallsBackToWinNtfRepo)),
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
            (nameof(LocalHttpServerTests.StateRejectsMissingRequiredFields), LocalHttpServerTests.StateRejectsMissingRequiredFields),
            (nameof(LocalHttpServerTests.StateRejectsInvalidStateValue), LocalHttpServerTests.StateRejectsInvalidStateValue),
            (nameof(LocalHttpServerTests.StateRejectsNumericAndCompoundStateValues), LocalHttpServerTests.StateRejectsNumericAndCompoundStateValues),
            (nameof(LocalHttpServerTests.StateRejectsBadJson), LocalHttpServerTests.StateRejectsBadJson),
            (nameof(LocalHttpServerTests.StateRejectsOversizedPayload), LocalHttpServerTests.StateRejectsOversizedPayload),
            (nameof(DockEndToEndTests.StateEndpointValidatesAndAccepts), DockEndToEndTests.StateEndpointValidatesAndAccepts),
            (nameof(DockEndToEndTests.RepoMergingAcrossNotifyAndState), DockEndToEndTests.RepoMergingAcrossNotifyAndState),
            (nameof(DockEndToEndTests.BadgeDecaysOneByOneWithoutExtending), DockEndToEndTests.BadgeDecaysOneByOneWithoutExtending),
            (nameof(DockEndToEndTests.ExpandedCompactHiddenLifecycle), DockEndToEndTests.ExpandedCompactHiddenLifecycle),
            (nameof(DockEndToEndTests.EdgeBarKeepsExpiringUntilHidden), DockEndToEndTests.EdgeBarKeepsExpiringUntilHidden),
            (nameof(DockEndToEndTests.BlockedRetainsIconAndRecyclesWhenStale), DockEndToEndTests.BlockedRetainsIconAndRecyclesWhenStale),
            (nameof(DockEndToEndTests.DoneErrorIdleRemovedWhenBadgeZero), DockEndToEndTests.DoneErrorIdleRemovedWhenBadgeZero),
            (nameof(DockEndToEndTests.SeqKeepsDoneOrderAgainstLateWorking), DockEndToEndTests.SeqKeepsDoneOrderAgainstLateWorking),
            (nameof(DockEndToEndTests.MultiSessionMergeAndChildAddsNoBadge), DockEndToEndTests.MultiSessionMergeAndChildAddsNoBadge),
            (nameof(DockEndToEndTests.DismissAllClearsEverything), DockEndToEndTests.DismissAllClearsEverything),
            (nameof(DockEndToEndTests.UrgentReposSortBeforeWorkingByRecency), DockEndToEndTests.UrgentReposSortBeforeWorkingByRecency),
            (nameof(DockEndToEndTests.OverflowPromotesAfterExpiry), DockEndToEndTests.OverflowPromotesAfterExpiry),
            (nameof(DockEndToEndTests.BlockedHeartbeatAddsBadgeOnce), DockEndToEndTests.BlockedHeartbeatAddsBadgeOnce),
            (nameof(DockEndToEndTests.LegacyNotifyFieldsUseGlobalExpiry), DockEndToEndTests.LegacyNotifyFieldsUseGlobalExpiry),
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
                Console.Error.WriteLine($"FAIL {test.Name}: {ex.Message}");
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
