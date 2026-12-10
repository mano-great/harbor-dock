# Harbor Dock

Harbor Dock is a Windows desktop dock with independent music-reactive icon motion, app and taskbar-pin synchronization, window previews, and a battery indicator on computers with a built-in battery.

## Install

Download and open HarborDock-Setup.msi. Setup registers Harbor Dock in Windows Installed apps, adds a Start menu shortcut, and starts it when you sign in. You can change its startup setting under Settings → Apps → Startup.

## Use

- Click an app icon to switch to an open window. Hover over apps with multiple open windows to see previews.
- Move across the dock to magnify nearby icons. The dock menu lets you turn off **Magnify icons on hover**. The bounce when opening an app follows the Windows animation preference.
- Right-click an app icon to open a new window or remove the icon from the dock.
- Drag shortcuts onto the dock or right-click the dock to add one.
- **Sync desktop and taskbar apps** is on by default. The dock picks up shortcuts from the user and public desktops and pins from the Windows taskbar. Use the dock menu to switch off syncing or restore removed icons.
- Use the dock menu to pause the music animation or restore the Windows taskbar and desktop icons.
- Move the pointer to the bottom edge of the primary screen to reveal the dock. Move away to slide it out of view. The dock also opens when Windows reports music or after Harbor Dock detects a sustained rhythm in the playback audio. The rhythm check may miss songs without a clear beat.
- Move the pointer to the top-right edge to reveal the desktop controls. **Show desktop** reveals the wallpaper and toggles your windows back. Select **Desktops** for Task View or **+** to create a virtual desktop.
- Move the pointer to the top-left edge for **Quick Settings** (Windows + A) and the **⌃** button, which opens the native hidden tray icons beside the top-left controls when Explorer provides the flyout.

The battery indicator appears automatically when Windows reports a built-in system battery. Full-screen apps on the primary monitor suppress the dock and desktop controls.

## Desktop shortcuts

- **Ctrl + Alt + H** opens the Harbor Desktop hub and lists each tool and its shortcut.
- **Ctrl + Alt + Space** opens Harbor Search. Type part of a name to find Start menu shortcuts and files in Desktop, Documents, and Downloads. Use the arrow keys and Enter to open a result.
- **Ctrl + Alt + O** opens Window Overview. Select a live preview to switch to a window on your current desktop. Page Up and Page Down move through larger groups of windows.
- **Ctrl + Alt + P** opens Quick Look for the selection in File Explorer. It previews images, text, and folders, and shows file details for other formats. In Harbor Search, select a result and press **Ctrl + Space**.
- **Ctrl + Alt + L** opens Window Layouts. Choose a half, corner, centered layout, or fill the screen's work area. Reopen the picker over that window to undo the last move.
- **Ctrl + Alt + F** toggles Focus Mode. It dims the active display around the foreground window. Press the same shortcut again to clear the shade.
- **Ctrl + Alt + C** opens Color Meter. Point at a color, press **Space** to freeze the reading, and press **Enter** to copy its hex code.
- Press **Esc** to dismiss a panel. Use **Animations** in the hub to control desktop effects.

## Build from source

On Windows, run build.ps1 and then build-setup.ps1 in PowerShell.

The build uses the .NET Framework C# compiler and WPF assemblies included with Windows. The installer builder uses Windows Installer automation and makecab.exe.

## Project files

- Dock.cs contains the dock UI, app synchronization, and window previews.
- Integration.cs reads audio levels, app shortcuts, and Windows taskbar pins.
- BatteryGauge.cs draws the battery indicator and checks system battery capabilities.
- AppWindows.cs finds app windows and renders their previews.
- MusicPlayback.cs reads playback status and media type from Windows media sessions (Windows 10 version 1809 or newer).
- DesktopControls.cs draws the virtual desktop controls and handles the edge animations.
- DesktopTools.cs provides the desktop search and window overview panels.
- TrayOverflow.cs opens and places the native Windows hidden tray icons flyout.
- build-setup.ps1 creates the Windows Installer package.

No license has been added. All rights remain with the author.

