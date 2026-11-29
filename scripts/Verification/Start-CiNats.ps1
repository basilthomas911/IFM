[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsDirectory)
$ErrorActionPreference='Stop'
$ResultsDirectory=[IO.Path]::GetFullPath($ResultsDirectory)
[IO.Directory]::CreateDirectory($ResultsDirectory) | Out-Null
$release=Invoke-RestMethod 'https://api.github.com/repos/nats-io/nats-server/releases/tags/v2.12.0'
$name='nats-server-v2.12.0-windows-amd64.zip'
$asset=$release.assets | Where-Object name -eq $name
$archive=Join-Path $ResultsDirectory $name
Invoke-WebRequest $asset.browser_download_url -OutFile $archive
$checksums=$release.assets | Where-Object name -Match 'SHA256SUMS$' | Select-Object -First 1
if(-not $checksums){throw 'NATS release checksums are missing'}
$manifest=(Invoke-WebRequest $checksums.browser_download_url).Content
if($manifest -is [byte[]]){$manifest=[Text.Encoding]::UTF8.GetString($manifest)}
$expected=([regex]::Match($manifest,"(?m)^([a-fA-F0-9]{64})\s+\*?$([regex]::Escape($name))\s*$")).Groups[1].Value
if(-not $expected -or (Get-FileHash $archive -Algorithm SHA256).Hash -ne $expected){throw 'NATS release checksum mismatch'}
Expand-Archive $archive -DestinationPath $ResultsDirectory -Force
$server=Join-Path $ResultsDirectory 'nats-server-v2.12.0-windows-amd64/nats-server.exe'
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start();$port=([Net.IPEndPoint]$listener.LocalEndpoint).Port;$listener.Stop()
$process=Start-Process $server -ArgumentList @('-js','-a','127.0.0.1','-p',"$port",'-sd',(Join-Path $ResultsDirectory 'data')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $ResultsDirectory 'stdout.log') -RedirectStandardError (Join-Path $ResultsDirectory 'stderr.log')
$deadline=[DateTime]::UtcNow.AddSeconds(20)
while($true){
 if($process.HasExited){throw 'Isolated NATS exited during startup'}
 $client=[Net.Sockets.TcpClient]::new()
 try{$client.Connect('127.0.0.1',$port);break}catch{if([DateTime]::UtcNow -ge $deadline){throw};Start-Sleep -Milliseconds 100}finally{$client.Dispose()}
}
$url="nats://127.0.0.1:$port"
$env:IFM_CI_NATS_URL=$url
"IFM_CI_NATS_URL=$url" >> $env:GITHUB_ENV
Write-Output "Isolated fixture broker started at $url (PID $($process.Id))"
