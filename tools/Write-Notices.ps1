# Collects the licenses of everything packed into the published exe. Run after "dotnet publish".
# Uses the exact package versions of that build, and fails when a license can't be found.
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot
$assets = Get-Content "$repo/src/CardIdler/obj/project.assets.json" -Raw | ConvertFrom-Json
$root = @($assets.packageFolders.PSObject.Properties.Name)[0]
$runtimes = @($assets.project.frameworks.PSObject.Properties)[0].Value.downloadDependencies

$webView = @($assets.libraries.PSObject.Properties.Name) -like 'Microsoft.Web.WebView2/*'
if (-not $webView) { throw "WebView2 isn't part of this build." }
$webViewVersion = @($webView)[0].Split('/')[1]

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
    @(".NET runtime $netVersion", "microsoft.netcore.app.runtime.win-x64/$netVersion/LICENSE.TXT"),
    @(".NET runtime $netVersion, third-party notices", "microsoft.netcore.app.runtime.win-x64/$netVersion/THIRD-PARTY-NOTICES.TXT"),
    @(".NET Windows Desktop runtime $desktopVersion", "microsoft.windowsdesktop.app.runtime.win-x64/$desktopVersion/LICENSE")
)

$line = '=' * 80
$all = "CardIdler.exe contains the software below. Card Idler's own license is in the file LICENSE.`r`n"
foreach ($entry in $texts) {
    $text = (Get-Content (Join-Path $root $entry[1]) -Raw -Encoding UTF8).Trim()
    $all += "`r`n$line`r`n$($entry[0])`r`n$line`r`n`r`n$text`r`n"
}
Set-Content $Output $all -Encoding UTF8
