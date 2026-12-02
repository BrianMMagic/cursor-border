' Starts CursorBorder.ps1 without a console window.
dir = CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName)
CreateObject("WScript.Shell").Run "powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File """ & dir & "\CursorBorder.ps1""", 0, False
