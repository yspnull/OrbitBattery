param([string]$Destination = "$PSScriptRoot\Orbit.exe", [switch]$Preview)
$ErrorActionPreference = "Stop"
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $opt = @('/nologo','/langversion:5','/codepage:65001','/optimize+','/platform:x64',"/out:$Destination",
      '/win32icon:Orbit.ico','/win32manifest:Orbit.manifest',
      "/reference:$fx\WPF\WindowsBase.dll","/reference:$fx\WPF\PresentationFramework.dll",
      "/reference:$fx\WPF\PresentationCore.dll","/reference:$fx\System.Xaml.dll",
      '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
      '/resource:Theme.xaml','/resource:Ball.xaml','/resource:Detail.xaml')
    $metadata = Get-ChildItem -LiteralPath "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata" -Recurse -Filter 'Windows.winmd' -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -match '^10\.0\.\d+\.\d+$' } | Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
    if ($metadata) {
        $opt += @('/define:DEVICE_NOTICES',"/reference:$($metadata.FullName)",
            "/reference:$fx\System.Runtime.WindowsRuntime.dll","/reference:$fx\System.Runtime.dll",
            "/reference:$fx\System.Runtime.InteropServices.WindowsRuntime.dll")
    }
    if ($Preview) { $opt += @('/target:exe','/main:Orbit.TestView','Preview.cs') }
    else { $opt += @('/target:winexe') }
    if ($metadata) { $opt += @('WatchEvents.cs') }
    & "$fx\csc.exe" @opt App.cs Face.cs Popup.cs LoginStartup.cs Model.cs Devices.cs FreeClip.cs Control.cs AudioLink.cs MousePower.cs Extras.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
} finally { Pop-Location }
