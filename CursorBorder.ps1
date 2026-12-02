# Cursor Border: outlines the monitor that contains the mouse cursor.
# Left-click the tray icon for settings, right-click for a menu, middle-click to turn on or off.
# Settings are saved in CursorBorder.settings.txt next to this script.
param([switch]$LoadOnly)
try {
    $ErrorActionPreference = 'Stop'
    Add-Type -Path (Join-Path $PSScriptRoot 'CursorBorder.cs') -ReferencedAssemblies System.Windows.Forms, System.Drawing, PresentationFramework, PresentationCore, WindowsBase, System.Xaml, UIAutomationTypes
    if (-not $LoadOnly) { [App]::Run(
        [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Panel.xaml')),
        (Join-Path ([Environment]::SystemDirectory) 'wscript.exe'),
        ('"' + (Join-Path $PSScriptRoot 'Start Cursor Border.vbs') + '"'),
        (Join-Path $PSScriptRoot 'CursorBorder.settings.txt')) }
} catch {
    if ($LoadOnly) { throw }
    Add-Type -AssemblyName System.Windows.Forms
    [void][Windows.Forms.MessageBox]::Show("Cursor Border could not run:`n`n$_", 'Cursor Border')
}
