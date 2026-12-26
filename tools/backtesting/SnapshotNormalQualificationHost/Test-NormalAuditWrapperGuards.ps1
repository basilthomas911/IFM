$ErrorActionPreference='Stop';$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$root=Join-Path $repo ('.artifacts/sp11b/wrapper-guards/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'));$null=New-Item -ItemType Directory -Path $root
$image=Join-Path $root 'NeverExecute.exe';[IO.File]::WriteAllText($image,'Guard fixture: not an executable');$sha=(Get-FileHash -LiteralPath $image).Hash.ToLowerInvariant()
$wrapper=Join-Path $repo 'tools/backtesting/Invoke-SP11bPrivateNormalAudit.ps1';$results=@()
foreach($name in @('FalseAdmission','WrongContract','WrongVersion','WrongPin')){
 $gate=[ordered]@{Version=1;Contract='NormalAuditOwnerAdmission.v1';RootAdmitted=$false}
 if($name-ceq'WrongContract'){$gate.Contract='AnythingElse'};if($name-ceq'WrongVersion'){$gate.Version=2}
 $path=Join-Path $root ($name+'.json');[IO.File]::WriteAllText($path,($gate|ConvertTo-Json));$hash=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant();if($name-ceq'WrongPin'){$hash='0'*64}
 try{& $wrapper -OwnerExecutable $image -ExecutableSha256 $sha -Admission $path -AdmissionSha256 $hash;throw 'TEST.EXPECTED_REJECTION'}catch{$expected=if($name-ceq'WrongPin'){'NORMAL.WRAPPER.PIN'}else{'NORMAL.WRAPPER.TRUE_REVIEWED_ADMISSION_REQUIRED'};if($_.Exception.Message-cne$expected){throw};$results+=@{Name=$name;Rejected=$true;Code=$_.Exception.Message}}
}
$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$null);$errors=$null;$null=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$errors);if($errors.Count){throw 'TEST.PARSER_ERRORS'}
$receipt=[ordered]@{Schema='IFM.SP11b.NormalWrapperGuardTests.v1';Passed=$results.Count;Failed=0;Results=$results;WrapperPath=$wrapper;WrapperSha256=(Get-FileHash -LiteralPath $wrapper).Hash.ToLowerInvariant();InfrastructureInvoked=$false;ChildExecutableInvoked=$false;StrategyEvaluations=0}
$path=Join-Path $root 'qualification.json';[IO.File]::WriteAllText($path,($receipt|ConvertTo-Json -Depth 8));[ordered]@{Path=$path;Sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()}|ConvertTo-Json
