# Cursor Border

A small Windows tray app that shows which monitor your mouse cursor is on.

## Features

- Thin border around the active monitor, on any sides you choose
- Or a simple line on the taskbar
- Optional circle around the cursor when you start moving it again
- Adjustable color, opacity and size
- Can start with Windows

## Install

1. Download `CursorBorder.exe` from the Releases page.
2. Put it in a folder where it can stay, then open it.
3. Click its tray icon for settings. Right-click for the menu. Middle-click turns it on or off.

The app is not code-signed, so Windows may warn you the first time you open it.

Built for Windows with .NET Framework 4.8. Tested on one Windows 11 PC.
Settings are saved in `%APPDATA%\Cursor Border`. Errors are recorded in `crash.log` in the same folder.

## Build it yourself

Close Cursor Border if it is running, then run this in the project folder:

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File build.ps1
```
