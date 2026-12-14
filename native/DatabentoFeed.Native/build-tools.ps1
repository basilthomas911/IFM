# Discovery only: never modifies Visual Studio Installer registration or installs tools.
function Select-NativeVisualStudioInstallation {
    param([object[]]$Instances)

    # Prefer healthy registrations, then the newest verified toolset. Installer can
    # mark an otherwise usable installation incomplete after a cancelled update.
    $ordered = @($Instances | Sort-Object @{ Expression = { $_.isComplete -and $_.isLaunchable }; Descending = $true },
        @{ Expression = { [version]$_.installationVersion }; Descending = $true })
    foreach ($instance in $ordered) {
        $root = $instance.installationPath
        if (-not $root -or -not (Test-Path -LiteralPath (Join-Path $root 'Common7\Tools\VsDevCmd.bat'))) { continue }
        $toolsets = @(Get-ChildItem -LiteralPath (Join-Path $root 'VC\Tools\MSVC') -Directory -ErrorAction SilentlyContinue)
        foreach ($toolset in $toolsets) {
            $required = @('bin\Hostx64\x64\cl.exe', 'bin\Hostx64\x64\link.exe', 'include\vector', 'lib\x64\libcmt.lib')
            $missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $toolset.FullName $_)) })
            if ($missing.Count -eq 0) { return $instance }
        }
    }
    return $null
}
