param([string]$OutputPath = (Join-Path $PSScriptRoot 'HarborDock.exe'))

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('PresentationFramework','PresentationCore','WindowsBase','UIAutomationClient','UIAutomationTypes') | ForEach-Object { '/reference:' + (Join-Path $framework "WPF\$_.dll") }
$mediaRefs = @('Windows.Foundation','Windows.Media') | ForEach-Object { '/reference:' + (Join-Path $env:WINDIR "System32\WinMetadata\$_.winmd") }
$mediaRefs += '/reference:' + (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll')
& "$framework\csc.exe" /nologo /target:winexe /optimize+ $refs $mediaRefs /reference:System.Runtime.WindowsRuntime.dll /reference:Microsoft.CSharp.dll /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$OutputPath" "$PSScriptRoot\Dock.cs" "$PSScriptRoot\Integration.cs" "$PSScriptRoot\BatteryGauge.cs" "$PSScriptRoot\AppWindows.cs" "$PSScriptRoot\MusicPlayback.cs" "$PSScriptRoot\DesktopControls.cs" "$PSScriptRoot\TrayOverflow.cs" "$PSScriptRoot\DesktopTools.cs" "$PSScriptRoot\QuickLook.cs" "$PSScriptRoot\WindowLayout.cs" "$PSScriptRoot\ColorMeter.cs"
exit $LASTEXITCODE



