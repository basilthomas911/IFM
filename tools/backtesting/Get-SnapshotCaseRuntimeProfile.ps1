[CmdletBinding()]
param([Parameter(Mandatory)][string]$CasePath)
$ErrorActionPreference='Stop'
$caseDocument=Get-Content -LiteralPath (Resolve-Path -LiteralPath $CasePath).Path -Raw | ConvertFrom-Json -Depth 100
# Case names are descriptive only. The closed, typed case declaration owns its profile.
$declared=[string]$caseDocument.profile
$runtimeId=switch -Exact ($declared) {
    'SnapshotDecision' {'SnapshotDecision.Runtime.v1'}
    'StatefulSnapshotSequence' {'StatefulSnapshotSequence.Runtime.v1'}
    'SnapshotWorkflowResearchComparison' {'SnapshotWorkflowResearchComparison.Runtime.v1'}
    'FeedIntegration' {'FeedIntegration.Runtime.v1'}
    'ApplicationLifecycle' {'ApplicationLifecycle.Runtime.v1'}
    default {throw "Unknown or missing typed case.profile '$declared'."}
}
[pscustomobject]@{ Profile=$declared; ProfileId=$runtimeId; CasePath=(Resolve-Path -LiteralPath $CasePath).Path }
