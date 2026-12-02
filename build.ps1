param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'build')
)

$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The 64-bit Windows .NET Framework C# compiler was not found.'
}

$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$exe = Join-Path $output 'LocalGameLauncher.exe'

$references = @(
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Runtime.Serialization.dll'
    'System.Xaml.dll'
    'WPF\WindowsBase.dll'
    'WPF\PresentationCore.dll'
    'WPF\PresentationFramework.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }

$sources = @(
    (Join-Path $PSScriptRoot 'App.cs')
    (Join-Path $PSScriptRoot 'Library.cs')
)
$resources = @(
    ('/resource:' + (Join-Path $PSScriptRoot 'MainWindow.xaml') + ',MainWindow.xaml')
    ('/resource:' + (Join-Path $PSScriptRoot 'GameDialog.xaml') + ',GameDialog.xaml')
    ('/resource:' + (Join-Path $PSScriptRoot 'SettingsWindow.xaml') + ',SettingsWindow.xaml')
    ('/resource:' + (Join-Path $PSScriptRoot 'assets\library-portal.png') + ',LibraryPortal.png')
)

& $compiler /nologo /target:winexe /platform:anycpu /optimize+ "/out:$exe" @references @resources @sources
if ($LASTEXITCODE -ne 0) {
    throw 'The launcher build failed.'
}

Write-Output $exe
