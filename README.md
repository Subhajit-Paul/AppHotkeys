# Windows Quick Launch

Windows Quick Launch is a Windows desktop app for assigning global keyboard shortcuts to launch applications.

## Use

Download Windows Quick Launch.exe from the Releases page and open it. Choose **Browse apps** to search installed apps by name and logo. Select an app and click **Assign shortcut**, or double-click to open it. Use **New shortcut** for a file, folder, or website. You can also enter an app URI such as `ms-settings:`.

Close the window or click **More actions ? Hide to tray** to keep shortcuts active in the background. Double-click the tray icon to edit assignments, or right-click it and choose **Exit** to stop the app. Assignments are saved in your Windows profile and are activated each time you open Windows Quick Launch.

Open **Key assignments** to browse saved assignments alongside documented Windows and common application defaults. Filter by **Shift**, **Alt**, **Ctrl**, and **Win** together, or search by action. Choose **Use for new action** or **Use for saved action**, then review the original behavior in the editor. Choose **Release keys** on a saved assignment to return those keys to their usual behavior. Pausing or exiting also suspends overrides.

The default list is a reference, not a live inventory of third-party programs. Some defaults depend on your Windows version, settings, or focused app. Overrides apply on the ordinary Windows desktop, globally or in the app specified under **Advanced options**. The viewer marks Win+L and Ctrl+Alt+Delete as protected. [Microsoft's Windows shortcut reference](https://support.microsoft.com/en-us/accessibility/windows/keyboard-shortcuts-in-windows).

Windows may reserve a key combination or another app may already be using it. Choose another combination or click **More actions ? Retry unavailable shortcuts** once the combination is free.

## Build

Open Windows PowerShell in this folder and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1`. The build uses the Windows .NET Framework C# compiler and produces Windows Quick Launch.exe in this folder.

## Actions and shortcuts

Use **Find app** to search Start menu shortcuts and running desktop apps. Drop a file or folder into the editor, or paste a path or website. Record a shortcut, or leave it blank to access the action through the palette.

Press **Ctrl + Alt + Space** to search saved actions and press Enter to run one. Edit the **Action palette** row to change this combination. The tray menu also opens the palette and lets you pause shortcuts temporarily.

Use **Advanced options** to always launch an app or limit a shortcut to a foreground executable such as notepad.exe. By default, executable targets and simple Windows shortcuts bring an existing window forward when possible.

The **More actions** menu supports launch groups, startup at sign-in, locating missing files, and XML backup and restore. Imports update matching action IDs, preserve unrelated entries, and report missing targets and shortcut conflicts.
