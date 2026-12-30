# Collects the licenses of everything packed into the published exe. Run after "dotnet publish".
# Uses the exact package versions of that build, and fails when a license can't be found.
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot
$assets = Get-Content "$repo/src/CardIdler/obj/project.assets.json" -Raw | ConvertFrom-Json
$root = @($assets.packageFolders.PSObject.Properties.Name)[0]
$runtimes = @($assets.project.frameworks.PSObject.Properties)[0].Value.downloadDependencies

function Get-PackageVersion($name) {
    $found = @($assets.libraries.PSObject.Properties.Name) -like "$name/*"
    if (-not $found) { throw "$name isn't part of this build." }
    return @($found)[0].Split('/')[1]
}
$webViewVersion = Get-PackageVersion 'Microsoft.Web.WebView2'
$skiaVersion = Get-PackageVersion 'SkiaSharp.NativeAssets.Win32'
$harfBuzzVersion = Get-PackageVersion 'HarfBuzzSharp.NativeAssets.Win32'
$angleVersion = Get-PackageVersion 'Avalonia.Angle.Windows.Natives'

# These packages don't contain their license. The texts are from the projects' own repositories, for exactly these versions.
$saved = @{ 'Avalonia' = '12.2.2'; 'MicroCom.Runtime' = '0.11.7'; 'Tmds.DBus.Protocol' = '0.94.1' }
foreach ($name in $saved.Keys) {
    $version = Get-PackageVersion $name
    if ($version -ne $saved[$name]) { throw "$name is now $version. Update its text in tools/licenses and the version in this script." }
}

function Get-RuntimeVersion($name) {
    $found = $runtimes | Where-Object name -eq $name
    if (-not $found) { throw "$name isn't part of this build. Publish it self-contained first." }
    # Written as a range from and to the same version.
    return $found.version.Trim('[', ']').Split(',')[0].Trim()
}
$netVersion = Get-RuntimeVersion 'Microsoft.NETCore.App.Runtime.win-x64'
$desktopVersion = Get-RuntimeVersion 'Microsoft.WindowsDesktop.App.Runtime.win-x64'

$texts = @(
    @("Microsoft WebView2 $webViewVersion", "microsoft.web.webview2/$webViewVersion/LICENSE.txt"),
    @("Microsoft WebView2 $webViewVersion, third-party notices", "microsoft.web.webview2/$webViewVersion/NOTICE.txt"),
    @("Avalonia $($saved['Avalonia'])", "$PSScriptRoot/licenses/Avalonia.txt"),
    @("Avalonia $($saved['Avalonia']), third-party notices", "$PSScriptRoot/licenses/Avalonia-notices.txt"),
    @("ANGLE $angleVersion", "avalonia.angle.windows.natives/$angleVersion/LICENSE"),
    @("SkiaSharp $skiaVersion", "skiasharp.nativeassets.win32/$skiaVersion/LICENSE.txt"),
    @("SkiaSharp $skiaVersion, third-party notices", "skiasharp.nativeassets.win32/$skiaVersion/THIRD-PARTY-NOTICES.txt"),
    @("HarfBuzzSharp $harfBuzzVersion", "harfbuzzsharp.nativeassets.win32/$harfBuzzVersion/LICENSE.txt"),
    @("HarfBuzzSharp $harfBuzzVersion, third-party notices", "harfbuzzsharp.nativeassets.win32/$harfBuzzVersion/THIRD-PARTY-NOTICES.txt"),
    @("MicroCom $($saved['MicroCom.Runtime'])", "$PSScriptRoot/licenses/MicroCom.txt"),
    @("Tmds.DBus $($saved['Tmds.DBus.Protocol'])", "$PSScriptRoot/licenses/Tmds.DBus.txt"),
    @(".NET runtime $netVersion", "microsoft.netcore.app.runtime.win-x64/$netVersion/LICENSE.TXT"),
    @(".NET runtime $netVersion, third-party notices", "microsoft.netcore.app.runtime.win-x64/$netVersion/THIRD-PARTY-NOTICES.TXT"),
    @(".NET Windows Desktop runtime $desktopVersion", "microsoft.windowsdesktop.app.runtime.win-x64/$desktopVersion/LICENSE")
)

$line = '=' * 80
$all = "CardIdler.exe contains the software below. Card Idler's own license is in the file LICENSE.`r`n"
foreach ($entry in $texts) {
    $path = if ([IO.Path]::IsPathRooted($entry[1])) { $entry[1] } else { Join-Path $root $entry[1] }
    $text = (Get-Content $path -Raw -Encoding UTF8).Trim()
    $all += "`r`n$line`r`n$($entry[0])`r`n$line`r`n`r`n$text`r`n"
}
Set-Content $Output $all -Encoding UTF8
