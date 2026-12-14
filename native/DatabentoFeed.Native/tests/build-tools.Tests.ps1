. (Join-Path $PSScriptRoot '..\build-tools.ps1')

Describe 'Native Visual Studio discovery' {
    BeforeEach {
        $script:missingPattern = '^$'
        Mock Test-Path { param($LiteralPath) $LiteralPath -notmatch $script:missingPattern }
        Mock Get-ChildItem { param($LiteralPath) [pscustomobject]@{ FullName = (Join-Path $LiteralPath '14.51.36231') } }
        $script:healthy = [pscustomobject]@{
            installationPath = 'C:\fixture\healthy'; installationVersion = '18.11.12345.1'
            isComplete = $true; isLaunchable = $true
        }
        $script:incomplete = [pscustomobject]@{
            installationPath = 'C:\fixture\incomplete'; installationVersion = '18.12.12412.261'
            isComplete = $false; isLaunchable = $false
        }
    }

    It 'prefers a healthy installation over a newer incomplete registration' {
        (Select-NativeVisualStudioInstallation @($script:incomplete, $script:healthy)).installationPath | Should Be $script:healthy.installationPath
    }

    It 'allows an incomplete registration when the required build files exist' {
        (Select-NativeVisualStudioInstallation @($script:incomplete)).installationPath | Should Be $script:incomplete.installationPath
    }

    It 'does not trust a healthy registration with a missing compiler' {
        $script:missingPattern = 'healthy.*\\cl\.exe$'
        (Select-NativeVisualStudioInstallation @($script:healthy, $script:incomplete)).installationPath | Should Be $script:incomplete.installationPath
    }

    It 'rejects an installation with missing standard-library headers' {
        $script:missingPattern = '\\include\\vector$'
        (Select-NativeVisualStudioInstallation @($script:incomplete)) | Should BeNullOrEmpty
    }

    It 'rejects an installation with no developer environment' {
        $script:missingPattern = '\\VsDevCmd\.bat$'
        (Select-NativeVisualStudioInstallation @($script:healthy)) | Should BeNullOrEmpty
    }

    It 'handles an empty discovery result' {
        (Select-NativeVisualStudioInstallation @()) | Should BeNullOrEmpty
    }
}
