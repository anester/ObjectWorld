# Acceptance matrix

Maps each scenario in spec §10 to the automated tests that verify it, plus the manual check (README,
"Manual smoke checks") where an automated test cannot cover the native window. Run everything with
`dotnet test`.

| ID | Scenario | Automated verification | Manual |
|---|---|---|---|
| A01 | Create button through workspace | `WorkspaceTests.CreatedObject_IsLiveImmediately`, `RenderingTests.ViewHost_CreatesUpdatesAndRemovesViews`, `ScriptingIntegrationTests.Workspace_RunsScript_AndReportsOutput` | 5 |
| A02 | Edit text via inspector and script | `InspectorTests.InspectorAndScriptEdits_ShareRuntimeState` | 4 |
| A03 | Move/resize object | `RenderingTests.DesignModeDrag_MovesObjectThroughRuntime`, `GeometryEditSessionTests.*`, persisted geometry in `SerializerTests.RoundTrip_PreservesTheWholeGraph` | 2, 3 |
| A04 | Run counter example | `BehaviorTests.CounterExample_ClickIncrementsAndUpdatesLabel` (spec text verbatim), `ScriptingIntegrationTests.ClickingButtonInInteractMode_RunsBehavior`, `ScriptingIntegrationTests.ProductionDispatcher_RunsCounterExampleEndToEnd` | 5 |
| A05 | Edit Click behavior live | `BehaviorTests.LiveEdit_AppliesToNextClick_WithoutResettingState` | 6 |
| A06 | Submit invalid C# behavior | `BehaviorTests.InvalidBehavior_IsRejected_AndLastValidOneKeepsWorking`, `ScriptingIntegrationTests.BehaviorEditor_RejectsInvalidSource_KeepingActiveBehavior` | 6 |
| A07 | Behavior throws | `BehaviorTests.ThrowingBehavior_IsLogged_ThenDisabledAfterRepeatedFailures`, `RuntimeTests.ObserverException_IsIsolatedAndLogged` | — |
| A08 | Save and reopen world | `SerializerTests.RoundTrip_PreservesTheWholeGraph`, `FileStoreTests.SaveThenLoad_RoundTrips`, `DocumentTests.CounterWorld_SurvivesRestart_AndResumesAfterTrust`, `DocumentTests.BehaviorEdit_RoundTrips` | 10 |
| A09 | Restore cyclic ordinary references | `SerializerTests.CyclicReferences_RoundTrip`, `CommandTests.CyclicOrdinaryReferences_AreAllowed` | — |
| A10 | Cyclic containment / invalid property | `CommandTests.Reparent_IntoOwnDescendant_IsRejected`, `CommandTests.SetProperty_RejectsInvalidValues_LeavingOldValue`, `InspectorTests.InvalidEdit_ShowsInlineError_AndKeepsOldValue` | 4 |
| A11 | Rename referenced target | `BehaviorTests.RenamingTargets_DoesNotBreakIdWiring`, `HandleTests.RenamingTarget_DoesNotBreakIdWiring` | — |
| A12 | Delete referenced object | `CommandTests.Delete_ReferencedObject_IsRejectedUntilReferenceCleared`, `ShellViewModelTests.DeleteSelected_ReferencedObject_ReportsErrorAndKeepsObject` | — |
| A13 | Open corrupted or unsupported file | `SerializerTests.MalformedDocuments_AreRejected`, `SerializerTests.InconsistentDocuments_AreRejected` (11 corruptions), `SerializerTests.FutureFormatVersion_IsRejectedWithClearMessage`, `DocumentTests.CorruptOrFutureFile_KeepsCurrentWorld` | 12 |
| A14 | Open without trust / safe mode | `DocumentTests.CounterWorld_SurvivesRestart_AndResumesAfterTrust`, `DocumentTests.TrustResetsOnEveryOpen`, `DocumentTests.OpenInSafeMode_DisablesBehaviorsEvenWhenTrusted`, `BehaviorTests.UntrustedSession_RunsNoAuthoredBehavior` | 7, 10 |
| A15 | Close world or delete clock | `ClockTests.DeletingClock_StopsItsTimer`, `ScriptingIntegrationTests.NewWorld_StartsFreshSession_AndStopsOldOne`, `WorkspaceTests.ClosedWorld_RejectsScriptWrites_NoCrossWorldMutation`, `RenderingTests.WorldReplacement_DisposesAllViews` | — |
| A16 | Save fails / revision changes during save | `FileStoreTests.FailedSave_LeavesExistingFileIntact`, `FileStoreTests.OlderSnapshot_NeverOverwritesNewer`, `DocumentTests.FailedSave_StaysDirty_AndReportsError`, `DocumentTests.ChangeDuringSave_LeavesWorldDirty` | — |
| A17 | Recursive event chain | `BehaviorTests.RecursiveChangedChain_IsBoundedWithDiagnostic`, `RuntimeTests.RunawayObserverCascade_IsBounded` | — |
| A18 | Build/test from clean clone | Verified by cloning into an empty directory and running the README commands (see the M4 commit). Package graph pinned by `packages.lock.json`, SDK by `global.json`. | — |
| A19 | Cancel cooperative script | `WorkspaceTests.CooperativeCancellation_IsObserved_AndStatusResets` | 8 |

## Not verified automatically

- Native window behavior: real mouse drag feel, file pickers and dialog appearance (manual checks 1–3, 10–12).
- Linux and macOS: the code avoids Windows-only APIs, but only Windows has been built and run.
- Non-cooperative runaway scripts: by design they cannot be stopped without ending the process (spec §5.1).
