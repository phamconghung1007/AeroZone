#Requires -Version 7
param([ValidateSet('Offline', 'Full', 'Sql')][string] $Mode = 'Offline')
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$requiredSqlTests = @(
    'ScheduleSqlTests.OnlineBankResultReadsLedgerAndEnforcesOwnershipAndDeadlines'
    'ScheduleSqlTests.OnlineBankSelectionRechecksConfigurationAndRecoversCollisionsAndLostCommit'
    'ScheduleSqlTests.OnlineBankPhoneProofRollsBackAndRecoversWithFreshSession'
    'ScheduleSqlTests.OnlineBankCapsHoldAtStartAndZeroDepositRequiresNoTransfer'
    'ScheduleSqlTests.OnlineConfirmationSnapshotAndUnchangedVerifiedPhoneKeepProfileAndLedger'
    'ScheduleSqlTests.OnlineConfirmationPhoneProofRollsBackAndRecoversLostCommit(missingPhone: False)'
    'ScheduleSqlTests.OnlineConfirmationPhoneProofRollsBackAndRecoversLostCommit(missingPhone: True)'
    'ScheduleSqlTests.OnlineConfirmationRechecksPhoneOwnershipExpiryAndConflictingBooking'
    'ScheduleSqlTests.CustomerDraftIsPrivateAndDoesNotReserveOrWriteBooking'
    'ScheduleSqlTests.CustomerGridAndQuoteMeasureCommittedReads'
    'ScheduleSqlTests.CustomerDraftExpiresAndRequiresFreshPriceAndActiveSession'
    'InitialDatabaseTests.InitialCreateAndRepeatedSeedPreserveFixturesAndUserEdits'
    'InitialDatabaseTests.ConflictingFixtureContactRollsBackTheEntireSeed'
    'InitialDatabaseTests.ContractChecksAndFilteredUniquenessAreEnforcedBySqlServer'
    'InitialDatabaseTests.BigintIdentitiesAndRowVersionWorkOnSqlServer'
    'SqlHealthTests.ReadinessUsesRuntimeLoginAndHidesDetailsWhenDatabaseIsUnavailable'
    'AuthenticationSqlTests.ResolvesOnlyEligibleUniqueIdentifiersAndPersistsAudit'
    'AuthenticationSqlTests.ConcurrentFailuresLockAccountAndExpiryAllowsSuccessfulReset'
    'AuthenticationSqlTests.CookiePolicyLogoutAndSessionInvalidationWorkOverHttps'
    'AuthenticationSqlTests.RuntimePermissionsRejectUnrelatedWritesAndDdl'
    'GoogleOidcTests.TrustedProviderValidatesCodeStateNonceAndTokenBeforeLinkedCustomerLogin'
    'GoogleOidcTests.DatabaseRejectsWrongCaseInactiveLockedAndOperationsEvenWithLinkedSubject'
    'GoogleOidcTests.RegistrationLinkUnlinkAndPasswordSetupRequireValidatedGoogleAndOwnerProofs'
    'GoogleOidcTests.GoogleOnlyProfileRequiresFreshProofFromItsLinkedSubject'
    'GoogleOidcTests.GoogleOnlyBookingContactRequiresFreshProofForDraftAndTarget'
    'AccountLifecycleSqlTests.SendResendExpiryBindingAndAttemptBoundaries'
    'AccountLifecycleSqlTests.ReservationQuotaIncludesTimeoutAndCannotBeBypassedWithNewFlows'
    'AccountLifecycleSqlTests.FailedVerificationBudgetSurvivesNewFlowsAndConcurrentRequests'
    'AccountLifecycleSqlTests.SingleConsumeRegistrationAndConflictRollbackUseRuntimePermissions'
    'AccountLifecycleSqlTests.RecoveryUsesVerifiedCustomerContactAndRotatesSessions'
    'AccountLifecycleSqlTests.RequiredPasswordChangeAndContactVerificationEnforceOwnerAndStamp'
    'AccountLifecycleSqlTests.GoogleBindingIsUniqueAndUnlinkRequiresUsableLocalMethod'
    'AccountLifecycleSqlTests.MvcRegistrationPersistsOnlyVerifiedContactAndRejectsCrossBrowserProof'
    'ManagementSqlTests.BranchAndCourtLifecycleUseRowVersionAndBlockOpenDependencies'
    'ManagementSqlTests.BankOwnershipSurvivesClearAndOpenMoneyBlocksChanges'
    'ManagementSqlTests.BankSnapshotsAndOnlinePendingPayRefBlockChanges'
    'ManagementSqlTests.EditCannotBypassPendingConfirmedOrCheckedInDeactivationGuards'
    'ManagementSqlTests.AdministrativeUnlockAndConcurrentCredentialsPreserveScopeAndState'
    'ManagementSqlTests.PagingUsesStableTwentyRowSqlPagesWithThousandRecordFixture'
    'ManagementSqlTests.ManagementPagesEnforceScopeAndTemporaryPasswordIsOneTime'
    'AccountLifecycleSqlTests.ProfileBindsOtpToOwnerAndVersionAndInvalidatesBothSessions'
    'AccountLifecycleSqlTests.CounterCreationAndRegistrationCompeteForTheSameNormalizedContact'
    'AccountLifecycleSqlTests.ContactChangeAndRecoveryCannotBothConsumeProofForTheSameStamp'
    'CustomerConfigurationSqlTests.OperationsScopeIsAppliedBeforePagingAndExactLookupDoesNotGrantDetail'
    'CustomerConfigurationSqlTests.CounterAndDeactivationProtectLinksWalkInAndOpenFinancialSources'
    'CustomerConfigurationSqlTests.TierAndSettingsWritesUseScopedPermissionsVersionsAndCurrentLoginPolicy'
    'CustomerConfigurationSqlTests.InFlightPreviewCannotPublishStaleSettingsAfterSave'
    'PriceRuleSqlTests.EditorEnforcesRolesCsrfAndUatGapWhilePublicPageShowsOnlyCommittedPrices'
    'PriceRuleSqlTests.ReplacementUsesSerializableLockAndRejectsConcurrentStaleAndAbaVersions'
    'PriceRuleSqlTests.PriceLockTimeoutRetriesWithFreshTransactionAndPreservesCommittedSetWhileWaiting'
    'PriceRuleSqlTests.FailuresAfterDeactivateOrInsertRollbackAndReadersWaitForCommittedSet'
    'PriceRuleSqlTests.ReplacementAndSeedPreserveHistoricalBookingAndPriceRowsWithNarrowRuntimeGrants'
    'BookingSqlTests.AvailabilityAndPreviewUseDayNeighborsWithoutWritingOrExposingOwners'
    'BookingSqlTests.CounterCreatePersistsExactQuotesAndKeepsHistoricalSnapshots'
    'BookingSqlTests.OnlineOwnIdentityLeadContactAndCounterPaymentDeadlinesUseCurrentState'
    'BookingSqlTests.CounterScopeRequiresActorBoundExactLookupAndRevalidatesPhoneAndLifecycle'
    'BookingSqlTests.SequenceUsesOperatingDayAcrossCourtsAndStopsAtMaximum'
    'BookingSqlTests.SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit(save: 1)'
    'BookingSqlTests.SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit(save: 2)'
    'BookingSqlTests.SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit(save: 3)'
    'BookingSqlTests.SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit(save: 4)'
    'BookingSqlTests.InvalidPricesFailClosedAndRuntimeGrantsDenyUnrelatedWrites'
    'BookingSqlTests.CreateWaitsForRealLifecycleChangeAndRechecksActiveResources(resource: "Branch")'
    'BookingSqlTests.CreateWaitsForRealLifecycleChangeAndRechecksActiveResources(resource: "Court")'
    'BookingSqlTests.CreateWaitsForRealLifecycleChangeAndRechecksActiveResources(resource: "Customer")'
    'BookingSqlTests.CreateWaitsForConfigurationAndUsesCommittedSnapshot(kind: "Price")'
    'BookingSqlTests.CreateWaitsForConfigurationAndUsesCommittedSnapshot(kind: "Settings")'
    'BookingSqlTests.CreateWaitsForConfigurationAndUsesCommittedSnapshot(kind: "Tier")'
    'BookingSqlTests.WaitForSequenceUsesFreshOnlineLeadAndRollsBackWithoutAllocation'
    'BookingSqlTests.ContendingSameCourtCreatesCommitExactlyOneBooking'
    'BookingSqlTests.SameDateAcrossCourtsContendsOnSequenceWithoutDuplicateCodes'
    'BookingSqlTests.ExactLookupProofExpiresAndIsBoundToSessionActorAndCurrentAuthorization'
    'BookingSqlTests.PreviewWaitsForCoherentConfigurationWithoutWriting'
    'BookingSqlTests.SequenceWaitAcceptsExactLeadAndUsesSameFinalSecondForDeadline'
    'BookingSqlTests.MalformedStoredOccupancyFailsClosedWithoutCandidate'
    'BookingSqlTests.FiftyIndependentSameSlotRequestsCommitOnlyOneBooking'
    'BookingSqlTests.ThousandIndependentSameSlotRequestsCommitOnlyOneBooking'
    'BookingSqlTests.ConcurrentSameKeyEquivalentPayloadCreatesOnceAndReplays'
    'BookingSqlTests.ConcurrentDifferentPayloadConflictsAndSameKeyAcrossActorsIsIndependent'
    'BookingSqlTests.ReplayIgnoresCreateOnlyChecksButRequiresCurrentAuthorizationAndUsesPersistedState'
    'BookingSqlTests.CounterReplayDoesNotRequireExpiredLookupButCannotCrossCurrentBranch'
    'BookingSqlTests.LostCommitAcknowledgementRecoversReceiptAndRetriesOnlyRead'
    'BookingSqlTests.UnresolvedCommitReturnsControlledErrorAndSameKeyCanBeRetried'
    'BookingSqlTests.RecoveryTimeoutPreservesCommittedBookingWithoutFailureAudit'
    'BookingSqlTests.CancellationAfterSqlCommitKeepsDurableSameKeyReplay'
    'BookingSqlTests.ReceiptIndexCollisionRollsBackThenReplaysWithFreshContext'
    'BookingSqlTests.TransientRollbackRetriesFreshContextAndExhaustionAuditsOnce'
    'BookingSqlTests.RetryRevalidatesTimeAndCancellationLeavesNoCommittedWrites'
    'BookingSqlTests.ConcurrentOnlineRequestsAcrossCourtsAndBranchesRespectGlobalCustomerCapacity'
    'BookingSqlTests.PendingLimitCountsExpiredAndExcludesOtherChannelsAndStatusesAtBoundaries'
    'BookingSqlTests.PendingCapacityWaitsForSettingsWriterAndUsesLoweredLimit'
    'BookingSqlTests.CashDepositsAndCheckInPersistAndReplayAcrossRowVersions'
    'BookingSqlTests.LifecycleCashLedgerAndReceiptRollBackTogether(stage: 1)'
    'BookingSqlTests.LifecycleCashLedgerAndReceiptRollBackTogether(stage: 2)'
    'BookingSqlTests.LifecycleCashLedgerAndReceiptRollBackTogether(stage: 3)'
    'BookingSqlTests.LifecycleDepositRecoversRealCommitAndCallerCancellation'
    'BookingSqlTests.LifecycleFinancialRequestsSerializeAndPreserveAppendOnlyGrants'
    'BookingSqlTests.VerifiedManualTransferIsUniqueAcrossBookingsAndActorScopes'
    'BookingSqlTests.LifecycleUsesOpenRefundsForNetAndRejectsInconsistentLedger'
    'BookingSqlTests.LifecycleOnlineDeadlineUsesLiveClockAndKeepsHistoricalSnapshots'
    'ScheduleSqlTests.ProjectsCommittedDayAndContactFinancialSnapshots'
    'ScheduleSqlTests.EnforcesScheduleRolesBranchIdorAndNoStoreWithBoundaryAudit'
    'ScheduleSqlTests.FailsClosedOnOverlappingAndMalformedStoredIntervals'
    'ScheduleSqlTests.ScheduleReadWaitsForCommittedBookingAndDoesNotChangeState'
    'ScheduleSqlTests.ConcurrentScheduleReadersReleaseLocksForRealBookingCreate'
    'ScheduleSqlTests.MeasuresAuthenticatedScheduleCommandsAndLatencyWithRepresentativeRows'
    'ScheduleSqlTests.CounterFormEnforcesScopeCsrfAndIndependentRateLimits'
    'ScheduleSqlTests.CounterPreviewAndCreatePersistUatSnapshotsAndReplay'
    'ScheduleSqlTests.CounterCustomerLookupAndQuickAddReuseScopeAndNormalizeDuplicates'
    'ScheduleSqlTests.CounterHttpOperatorsContendAndGapReturnsFieldWithoutWrites'
    'ScheduleSqlTests.CounterFixedRateHttpCreatesPreserveSqlIntegrity'
    'ScheduleSqlTests.LifecycleHttpValidatesAuthorityAndRecoversThePersistedPayment'
    'BookingSqlTests.FinalSettlementReplaysPartialAndZeroPaymentCompletion'
    'BookingSqlTests.FinalSettlementRollsBackPaymentBookingPointsAndReceipt(stage: 1)'
    'BookingSqlTests.FinalSettlementRollsBackPaymentBookingPointsAndReceipt(stage: 2)'
    'BookingSqlTests.FinalSettlementRollsBackPaymentBookingPointsAndReceipt(stage: 3)'
    'BookingSqlTests.FinalSettlementZeroPaymentRollsBackAndRecoversCallerCancellation'
    'BookingSqlTests.FinalSettlementsContendOnCustomerAcrossActorsAndCourts'
    'BookingSqlTests.FinalSettlementWaitsForTierWriterAndReadsCommittedThreshold'
    'BookingSqlTests.FinalSettlementCompletedAdjustmentPreservesHistoryAndReusesSignedLoyalty'
    'BookingSqlTests.FinalSettlementSeparatesOpenRefundsAndAnonymousPoints'
    'BookingSqlTests.FinalSettlementSharesManualTransferIdentityWithDepositsAndOtherFinals'
    'ScheduleSqlTests.FinalSettlementHttpScopesMutationAndZeroReceipt'
    'BookingSqlTests.CancellationReservesOnlyOnceAndSettlementWritesThePositiveLedger'
    'BookingSqlTests.CancellationRechecksCutoffAndRollsBackStateRefundAndReceipt'
    'BookingSqlTests.StaffCanReserveOnlyObjectiveOverpaymentUnderConcurrentDifferentKeys'
    'BookingSqlTests.RejectingErroneousMandatoryRefundReplacesItAtomically'
    'BookingSqlTests.CompletedRefundReusesSignedLoyaltyWithoutReopeningOrDowngrading'
    'BookingSqlTests.InvoicePreviewIsReadOnlyAndConcurrentPrintsHaveDistinctCopyNumbers'
    'BookingSqlTests.OutsideRefundRespectsBankSourceAndReferenceWithoutBookingLedgerWrites'
    'ScheduleSqlTests.CancellationHttpScopesOwnershipAndEnforcesCsrfAndRowVersion'
    'BookingSqlTests.RefundApprovalAndSettlementSerializeAcrossManagersAtTheSourceLock'
    'BookingSqlTests.RefundAndCompletionWaitOnOneCustomerAndPreserveBothPointDeltas'
    'BookingSqlTests.PayoutRollsBackAllStagesAndRecoversCancellationAfterCommit(stage: 1)'
    'BookingSqlTests.PayoutRollsBackAllStagesAndRecoversCancellationAfterCommit(stage: 2)'
    'BookingSqlTests.PayoutRollsBackAllStagesAndRecoversCancellationAfterCommit(stage: 3)'
    'BookingSqlTests.CancellationCompetesWithDepositOrCheckInUnderTheSameCustomerLock(checkIn: False)'
    'BookingSqlTests.CancellationCompetesWithDepositOrCheckInUnderTheSameCustomerLock(checkIn: True)'
    'BookingSqlTests.WalkInCreatesCheckedInAndReplaysAfterTimeMoves'
    'BookingSqlTests.WalkInAnonymousSingletonHasNoDiscountOrPoints'
    'BookingSqlTests.WalkInChecksElapsedOccupancyAndFreshTimeAfterSequenceWait'
    'BookingSqlTests.FixedGenerationPersistsOriginalPartialOutcomeAndRejectsDuplicateChain'
    'BookingSqlTests.FixedAllConflictDoesNotAllocateScheduleSequenceOrReceipt'
    'BookingSqlTests.FixedConcurrentKeysAndPartiallyOverlappingTimeUseActualOccupancy'
    'BookingSqlTests.FixedBatchRollsBackAtEveryWriteBoundary(stage: 1)'
    'BookingSqlTests.FixedBatchRollsBackAtEveryWriteBoundary(stage: 3)'
    'BookingSqlTests.FixedBatchRollsBackAtEveryWriteBoundary(stage: 8)'
    'BookingSqlTests.FixedBatchRollsBackAtEveryWriteBoundary(stage: 14)'
    'BookingSqlTests.FixedBatchRecoversTrueCommitAndZeroEligibleCancellationPreservesHistory'
    'BookingSqlTests.FixedCancellationRechecksCutoffCreatesObligationAndRollsBack'
    'ScheduleSqlTests.RecurringHttpEnforcesScopeCsrfAndReadsFixedCancellationPreview'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "deposit", fixedFirst: True)'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "deposit", fixedFirst: False)'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "check-in", fixedFirst: True)'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "check-in", fixedFirst: False)'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "individual cancellation", fixedFirst: True)'
    'BookingSqlTests.FixedCancellationSerializesWithChildMutation(mutation: "individual cancellation", fixedFirst: False)'
    'BookingSqlTests.FixedGenerationAndCounterCreateContendOnCourt'
    'BookingSqlTests.FixedCancellationRollsBackParentChildrenAndReceipt(zero: False, stage: 1)'
    'BookingSqlTests.FixedCancellationRollsBackParentChildrenAndReceipt(zero: False, stage: 5)'
    'BookingSqlTests.FixedCancellationRollsBackParentChildrenAndReceipt(zero: True, stage: 1)'
    'BookingSqlTests.OnlineHardExpiryReleasesSlotAndCreatesOnlyMissingRefund'
    'BookingSqlTests.FixedExpiryAndNoShowKeepParentAndHistoricalPayments'
    'BookingSqlTests.OnlineStoredGraceExpiresAtHAndNoShowAtEnd'
    'BookingSqlTests.WorkerSerializesAgainstCancellationAtSqlLock(fixedChain: True, workerFirst: True)'
    'BookingSqlTests.WorkerSerializesAgainstCancellationAtSqlLock(fixedChain: True, workerFirst: False)'
    'BookingSqlTests.WorkerSerializesAgainstCancellationAtSqlLock(fixedChain: False, workerFirst: True)'
    'BookingSqlTests.WorkerSerializesAgainstCancellationAtSqlLock(fixedChain: False, workerFirst: False)'
    'BookingSqlTests.WorkerSerializesAgainstLifecycleAtSqlLock(operation: "deposit", workerFirst: True)'
    'BookingSqlTests.WorkerSerializesAgainstLifecycleAtSqlLock(operation: "deposit", workerFirst: False)'
    'BookingSqlTests.WorkerSerializesAgainstLifecycleAtSqlLock(operation: "check-in", workerFirst: True)'
    'BookingSqlTests.WorkerSerializesAgainstLifecycleAtSqlLock(operation: "check-in", workerFirst: False)'
    'BookingSqlTests.WorkerSerializesAgainstLifecycleAtSqlLock(operation: "worker", workerFirst: True)'
    'BookingSqlTests.WorkerRollbackAndLostCommitAreSafeAndPublishOnce'
    'BookingSqlTests.WorkerCancellationBeforeAndAfterCommitPreservesAtomicEffects'
    'BookingSqlTests.FixedInvalidationUsesOnlyCommittedAffectedDays'
    'OtpMaintenanceSqlTests.DedicatedPrincipalClosesLeasesAndRetainsLatestTimestamp'
    'AccountLifecycleSqlTests.OtpCleanupDuringProviderCallbackPreservesIssuedCodeAndQuota'
    'AccountLifecycleSqlTests.OtpCleanupSerializesWithResendAndConsumeOnSqlLocks'
    'ScheduleSqlTests.HubRevalidatesScopeSwitchesBranchesAndIsolatesSignals'
    'ScheduleSqlTests.AuditUiFiltersPagesAndRedactsBigintDetails'
    'ScheduleSqlTests.WorkerStartupHonorsConfigurationAndRestartDoesNotRepeat'
    'ScheduleSqlTests.WorkerDrainsMoreThanOneBatchAtStartupPastMalformedCandidate'
)

function Invoke-TestSuite([string] $Project, [string] $Suite, [string] $Filter, [string[]] $Required = @()) {
    $suiteResults = Join-Path $results $Suite
    $testArgs = @('test', "tests/AeroZone.$Project/AeroZone.$Project.csproj", '--configuration', 'Release',
        '--no-build', '--no-restore', '--results-directory', $suiteResults, '--logger', "trx;LogFileName=$Suite.trx",
        '--collect', 'XPlat Code Coverage')
    if ($Filter) { $testArgs += @('--filter', $Filter) }
    $testArgs += @('--', 'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=[AeroZone.Application]*')
    & dotnet @testArgs
    $exit = $LASTEXITCODE

    $report = Join-Path $suiteResults "$Suite.trx"
    if (-not (Test-Path -LiteralPath $report)) { throw "$Suite did not produce a test report (exit $exit)." }
    [xml] $trx = Get-Content -Raw -LiteralPath $report
    $counts = $trx.TestRun.ResultSummary.Counters
    $passed = [int] $counts.passed
    $total = [int] $counts.total
    $failed = [int] $counts.failed
    $skipped = [int] $counts.notExecuted
    $caseResults = @($trx.SelectNodes("//*[local-name()='Results']/*[local-name()='UnitTestResult']"))
    $incomplete = @($caseResults | Where-Object { $_.GetAttribute('outcome') -ne 'Passed' })
    Write-Host "$Suite finished: $passed passed, $failed failed, $skipped skipped (exit $exit)."
    if ($exit -ne 0 -or $total -lt 1 -or $passed -ne $total -or $failed -ne 0 -or $skipped -ne 0 -or
        $caseResults.Count -ne $total -or $incomplete.Count -ne 0) {
        throw "$Suite requires all discovered tests to pass without skips."
    }
    $passedNames = @($caseResults | ForEach-Object { $_.GetAttribute('testName') })
    foreach ($name in $Required) {
        if ("AeroZone.IntegrationTests.$name" -cnotin $passedNames) {
            throw "Required SQL test absent from the passed TRX results: $name"
        }
    }
    if (@(Get-ChildItem -Path "$suiteResults/*/coverage.cobertura.xml" -File).Count -ne 1) {
        throw "$Suite did not produce a coverage report."
    }
}

function Assert-ApplicationCoverage {
    $lines = @{}
    foreach ($report in Get-ChildItem -Path "$results/*/*/coverage.cobertura.xml" -File) {
        [xml] $coverage = Get-Content -LiteralPath $report.FullName -Raw
        foreach ($line in $coverage.SelectNodes("//package[@name='AeroZone.Application']/classes/class/lines/line")) {
            $key = "$($line.ParentNode.ParentNode.GetAttribute('filename')):$($line.GetAttribute('number'))"
            $lines[$key] = $lines[$key] -or [long]$line.GetAttribute('hits') -gt 0
        }
    }
    if ($lines.Count -eq 0) { throw 'Application coverage report contains no executable lines.' }
    $covered = @($lines.Values | Where-Object { $_ }).Count
    Write-Host ('Application line coverage: {0:P2} ({1}/{2}).' -f ($covered / $lines.Count), $covered, $lines.Count)
    if ($covered * 100 -lt $lines.Count * 85) { throw 'Application line coverage must be at least 85%.' }
}

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $results = Join-Path (Get-Location).Path "artifacts/test-results/$([Guid]::NewGuid().ToString('N'))"
    if ($Mode -ne 'Offline') {
        if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Full SQL verification requires Docker.' }
        $endpoint = if ($IsWindows) { 'npipe:////./pipe/docker_engine' } else { 'unix:///var/run/docker.sock' }
        $engine = & docker --host $endpoint info --format '{{.OSType}}/{{.Architecture}}'
        if ($LASTEXITCODE -ne 0 -or $engine -notin @('linux/x86_64', 'linux/amd64')) {
            throw 'Full SQL verification requires a local Docker Linux amd64 engine.'
        }
    }
    if ($Mode -ne 'Sql') {
        Invoke-TestSuite UnitTests unit ''
        Invoke-TestSuite IntegrationTests integration-offline 'Category!=SqlServer'
    }
    if ($Mode -ne 'Offline') {
        Invoke-TestSuite IntegrationTests integration-sql 'Category=SqlServer' $requiredSqlTests
    }
    if ($Mode -eq 'Full') { Assert-ApplicationCoverage }
}
finally {
    Pop-Location
}
