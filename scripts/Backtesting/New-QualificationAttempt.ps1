function New-QualificationAttempt {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$OutputDirectory,
          [Parameter(Mandatory)][string]$CaseDirectory,
          [Parameter(Mandatory)][string]$OriginalsName)
    # Never overwrite an interrupted attempt, including originals collected before verification failed.
    for ($attempt = 1; ; $attempt++) {
        $suffix = if ($attempt -eq 1) { '' } else { '-retry-' + $attempt }
        $directory = Join-Path $OutputDirectory ($CaseDirectory + $suffix)
        $originals = Join-Path $OutputDirectory ($OriginalsName + $suffix)
        if ((Test-Path -LiteralPath $directory) -or (Test-Path -LiteralPath $originals)) { continue }
        New-Item -ItemType Directory -Path $directory -ErrorAction Stop | Out-Null
        return [pscustomobject]@{ Directory=$directory; Originals=$originals }
    }
}
