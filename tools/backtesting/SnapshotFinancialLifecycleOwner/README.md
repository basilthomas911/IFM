# Morning Bull profit: financial lifecycle launch route

This implements the launch path; it does **not** authorize or prove a lifecycle. Development and financial lifecycle tests remain stopped. No active lifecycle admission, policy or root gate has been authored. `HappyLifecycleQualified` remains false until the independent financial lifecycle oracle and durability checks pass.

The same immutable child apphost supports its original `--pretrade` route and an explicit `--run` route. The parent apphost supports a separate `--lifecycle` branch. The latter uses the existing `CaseController`, Worker V2 commands, original supervisor and W04 provisioning/observation/retirement owners. It calls the existing financial worker/factory, C# workflow, single actor, native driver and reconciliation code. It does not use the pretrade zero-order result contract for financial results.

## Required reviewed inputs (schema only; no active examples)

Every pin below is an absolute `Path`, exact `Bytes` and lowercase `Sha256`. The root gate must include the complete parent/child file roster and additional consumed source/configuration pins. These are future review requirements, not files to generate while execution remains stopped.

| Document | Required fields |
| --- | --- |
| Root gate | `Version=1`, `Contract=FinancialLifecycleRootLaunch.v1`, `RootAdmitted`, `DevelopmentAllowed=false`, `StrategyEvaluationAllowed`, `OrderSubmissionAllowed`, `LifecycleAllowed`, `StandingLifecycleStopReleased`, `Role=MorningBullProfit.FirstFinancialLifecycle`, fixed nonempty `StartOperationId`; pins `OwnerAdmissionTemplate`, `PrivateRootRecipe`, `ParentPackage`, `ChildPackage`, `Profile`, `Case`, `EffectPolicy`, `OwnerExecutable`, `Wrapper`, `PostgresInitializer`, `ConsoleHelper`, `Resources`, and complete `Pins`. All admission/release booleans must be explicitly true only after authorization. |
| Private root recipe | `Version=1`, `Contract=FinancialLifecyclePrivateRootRecipe.v1`, `ComponentRoot=<repository>/.artifacts/w04/private/components/financial-lifecycle-<StartOperationId in N format>`, `OwnerConfigurationBinding=ExactPrivateInitializerOwnerFilePin.v1`. The directory must be fresh and cannot be reused after interruption. |
| Unadmitted owner template | `Version=1`, `Contract=FinancialLifecycleOwnerAdmission.v1`, pins `InfrastructureAdmission`, `OwnerPackage`, `ChildPackage`, `Profile`, `Case`, `EffectPolicy`; `OwnerConfiguration=null`, fixed matching `StartOperationId`, `FinancialLifecycleAuthorized`, `SingleAttemptOnly`. It is not acceptable to the worker/owner while configuration is null. |

The approved wrapper's sole runtime association replaces that null configuration with the exact original private initializer's `postgres-owner.json` pin. All other template fields remain the reviewed values. The original controller then allocates its fresh attempt, and the owner derives the **existing** `FinancialLifecycleExecutionPolicy` for that exact run, generation, controller epoch and fixed start operation. Default pretrade admission, an old result, an oracle or a retired grant cannot supply this authority. The fresh run must still produce and bind its own actual unused-account/startup qualification before business admission.

The wrapper is limited to case ID `SP12.MorningBull.Profit.ApplicationLifecycle.v2` and the `ApplicationLifecycle` profile. Its source is an external root-roster pin; managed package manifests remain confined to their own directories.

## Future command after readiness review and explicit release

Validate the reviewed gate without starting anything:

```powershell
pwsh -File tools/backtesting/Invoke-FinancialLifecyclePrivate.ps1 `
  -Admission <reviewed-root-gate.json> -AdmissionSha256 <exact-sha256>
```

Only after the standing lifecycle stop has been explicitly released, the same command with `-Execute` starts the owned private attempt. This document is not that release. The existing F3 pretrade wrapper remains unchanged and continues to prohibit strategy evaluation, order submission and lifecycles.

## Completion and failure evidence

The boundary returns authenticated ownership promptly; actual preparation waits for the original controller's Running commitment. Genuine completed native source work, rather than a heartbeat, refreshes preparation progress under the existing fixed preparation allowance. One initial-start command is sent only after actual current-run qualification and exact owners-bound evidence.

A successful financial worker result requires its original subject, sealed entry cut, actual two-cut readback, flat account, no pending/uncertain obligations, joined financial writers/native/physical owners and original process joins. Historical closed orders and fills are allowed. The concrete preservation service archives all user tables through the existing read-only observer, the actual emulator ledger, financial readback, authority, protection/subscription and worker-finalization evidence. Existing W04 retirement preserves the complete database original before removing the owned database/principal. Unresolved work retains the original process/resources; there is no forced close, acknowledgement, strategy resume or process kill.

`ProcessLaunched`, authenticated business admission and observed lifecycle execution are separate fields. Missing proof remains unknown. These component/source qualifications do not replace the actual final-package pretrade readiness check, the first financial open/close oracle or its later regression barrier.
