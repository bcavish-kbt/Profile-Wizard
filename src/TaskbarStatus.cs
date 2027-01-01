using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProfileWizard
{
    // The app's taskbar button: green progress while an operation runs, red with an error badge when one fails,
    // so a failure is visible from the taskbar even when the window is behind others or minimized.
    internal sealed class TaskbarStatus
    {
        [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList3
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
            void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
            void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
            void SetProgressState(IntPtr hwnd, int state);
            void RegisterTab(IntPtr tab, IntPtr hwnd);
            void UnregisterTab(IntPtr tab);
            void SetTabOrder(IntPtr tab, IntPtr insertBefore);
            void SetTabActive(IntPtr tab, IntPtr hwnd, uint reserved);
            void ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarSetImageList(IntPtr hwnd, IntPtr images);
            void SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
            void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
            void SetThumbnailClip(IntPtr hwnd, IntPtr clip);
        }
        [ComImport, Guid("56fdf344-fd6d-11d0-958a-006097c9a090"), ClassInterface(ClassInterfaceType.None)]
        class TaskbarList { }

        internal const int NoProgress = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8;
        readonly Form owner;
        ITaskbarList3 list;
        bool failed;
        internal int State { get; private set; }
        internal bool Badge { get; private set; }
        internal int Percent { get; private set; }
        internal TaskbarStatus(Form owner) { this.owner = owner; }

        ITaskbarList3 List()
        {
            if (list != null) return list;
            try { var created = (ITaskbarList3)new TaskbarList(); created.HrInit(); list = created; }
            catch (Exception) { list = null; }
            return list;
        }
        void Apply(Action<ITaskbarList3, IntPtr> change)
        {
            if (owner == null || !owner.IsHandleCreated) return;
            var taskbar = List(); if (taskbar == null) return;
            try { change(taskbar, owner.Handle); } catch (Exception) { }
        }
        // Whole-operation percent for the taskbar: phases count equally, so the bar never runs backwards between steps.
        internal static int? Overall(ProgressStatus value)
        {
            if (value == null) return null;
            if (value.PhaseTotal <= 0 || value.OverallPhase <= 0) return value.Percent;
            int step = value.Percent ?? 0;
            return Math.Min(100, (int)((100.0 * (value.OverallPhase - 1) + step) / value.PhaseTotal));
        }
        // Running operation: percent, or null while the step can't estimate it.
        internal void Running(int? percent)
        {
            if (failed) Clear();
            int state = percent.HasValue ? Normal : Indeterminate, value = percent ?? 0;
            if (state == State && value == Percent) return;
            State = state; Percent = value;
            Apply(delegate(ITaskbarList3 t, IntPtr h) { t.SetProgressState(h, state); if (state == Normal) t.SetProgressValue(h, (ulong)value, 100); });
        }
        // Failure: a full red bar plus a red error badge on the app's button; FlashWindowEx (OperationAlerts) flashes it too.
        internal void Failed(string message)
        {
            failed = true; State = Error; Percent = 100; Badge = true;
            Apply(delegate(ITaskbarList3 t, IntPtr h)
            {
                t.SetProgressState(h, Error); t.SetProgressValue(h, 100, 100);
                t.SetOverlayIcon(h, SystemIcons.Error.Handle, "Operation failed: " + message);
            });
        }
        internal void Clear()
        {
            failed = false; State = NoProgress; Percent = 0; Badge = false;
            Apply(delegate(ITaskbarList3 t, IntPtr h) { t.SetProgressState(h, NoProgress); t.SetOverlayIcon(h, IntPtr.Zero, null); });
        }
    }
}
