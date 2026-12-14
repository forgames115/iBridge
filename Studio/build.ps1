Set-Location -LiteralPath $PSScriptRoot
$fw="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$win="$env:windir\System32\WinMetadata"
$rt=(Get-ChildItem "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Runtime" -Recurse -Filter System.Runtime.dll | Select-Object -First 1).FullName
& "$fw\csc.exe" /nologo /codepage:65001 /r:System.Web.Extensions.dll /r:"$fw\System.Runtime.WindowsRuntime.dll" /r:"$rt" /r:"$win\Windows.Foundation.winmd" /r:"$win\Windows.Media.winmd" /r:"$win\Windows.Graphics.winmd" /r:"$win\Windows.Storage.winmd" /r:"$win\Windows.Globalization.winmd" /target:winexe /out:iBridgeStudio.exe Studio.cs Devices.cs Panel.cs Reader.cs Runner.cs Assist.cs
exit $LASTEXITCODE
