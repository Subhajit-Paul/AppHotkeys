# App Hotkeys

App Hotkeys is a Windows desktop app for assigning global keyboard shortcuts to launch applications.

## Use

Download AppHotkeys.exe from the Releases page and open it. Click **Add shortcut**, browse to an executable or a Windows shortcut, and choose a modifier and key. You can also enter an app URI such as `ms-settings:`.

Close the window or click **Hide to tray** to keep shortcuts active in the background. Double-click the tray icon to edit assignments, or right-click it and choose **Exit** to stop the app. Assignments are saved in your Windows profile and are activated each time you open App Hotkeys.

Windows may reserve a key combination or another app may already be using it. Choose another combination or click **Retry unavailable** once the combination is free.

## Build

Open Windows PowerShell in this folder and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1`. The build uses the Windows .NET Framework C# compiler and produces AppHotkeys.exe in this folder.
