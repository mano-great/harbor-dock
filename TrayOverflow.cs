using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

internal static class TrayOverflow {
    static readonly string[] FlyoutClasses = { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" };

    internal static bool Open(IntPtr taskbar, Shell.Point anchor) {
        if (taskbar == IntPtr.Zero) return false;
        try {
            var existing = VisibleFlyout();
            if (existing != IntPtr.Zero) return Place(existing, anchor);

            Shell.FocusNotificationArea();
            var elapsed = Stopwatch.StartNew();
            bool invoked = false, showedTaskbar = false;
            while (elapsed.ElapsedMilliseconds < 700) {
                var flyout = VisibleFlyout();
                if (flyout != IntPtr.Zero) return Place(flyout, anchor);
                if (!invoked && !showedTaskbar && elapsed.ElapsedMilliseconds >= 160) {
                    showedTaskbar = true;
                    Shell.ShowWindow(taskbar, 4);
                    Shell.FocusNotificationArea();
                }
                if (!invoked) {
                    var focused = AutomationElement.FocusedElement;
                    var root = AutomationElement.FromHandle(taskbar);
                    var chevron = IsChevron(focused) && focused.Current.ProcessId == root.Current.ProcessId
                        ? focused : FindChevron(root);
                    invoked = chevron != null && Invoke(chevron);
                }
                Thread.Sleep(40);
            }
        } catch (ElementNotAvailableException) {
            // Explorer can rebuild the tray as apps add or remove icons.
        } catch (InvalidOperationException) {
            // The taskbar or its accessibility provider can disappear during a restart.
        } catch (System.Runtime.InteropServices.COMException) {
            // Explorer didn't provide a usable native tray control.
        }
        return false;
    }

    static AutomationElement FindChevron(AutomationElement root) {
        var known = new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationChevron"),
            new PropertyCondition(AutomationElement.NameProperty, "Show hidden icons", PropertyConditionFlags.IgnoreCase));
        return root.FindFirst(TreeScope.Descendants, known);
    }

    static bool IsChevron(AutomationElement element) {
        if (element == null) return false;
        var info = element.Current;
        return info.AutomationId == "NotificationChevron" || info.AutomationId == "OverflowButton"
            || String.Equals(info.Name, "Show hidden icons", StringComparison.OrdinalIgnoreCase);
    }

    static bool Invoke(AutomationElement element) {
        object pattern;
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) {
            ((InvokePattern)pattern).Invoke();
        } else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) {
            ((TogglePattern)pattern).Toggle();
        } else {
            element.SetFocus();
            if (!IsChevron(AutomationElement.FocusedElement)) return false;
            Shell.ActivateTrayButton();
        }
        return true;
    }

    internal static IntPtr VisibleFlyout() {
        foreach (var className in FlyoutClasses) {
            IntPtr flyout = Shell.FindWindow(className, null);
            if (flyout != IntPtr.Zero && Shell.IsWindowVisible(flyout)) return flyout;
        }
        return IntPtr.Zero;
    }

    static bool Place(IntPtr window, Shell.Point anchor) {
        const uint NoSize = 1, NoActivate = 16, NoOwnerZOrder = 0x200;
        Shell.SetWindowPos(window, new IntPtr(-1), anchor.x, anchor.y, 0, 0, NoSize | NoActivate | NoOwnerZOrder);
        return true;
    }
}

