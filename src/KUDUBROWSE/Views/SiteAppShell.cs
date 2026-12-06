// What Windows needs for a site app to look like an app of its own: shortcuts that start it ("KUDUBROWSE.exe --app
// app-1") and its window marked with the same taskbar id (AppUserModelID), so it gets its own taskbar button with its
// own picture, and pinning that button starts the app again. Done through Windows' own shell interfaces.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Kudubrowse.Core;

namespace Kudubrowse.Views
{
    public static class SiteAppShell
    {
        /// <summary>The taskbar id, and what pinning the button runs, under its name and picture.</summary>
        private static readonly Guid AppUserModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        private const uint IdKey = 5, RelaunchCommandKey = 2, RelaunchIconKey = 3, RelaunchNameKey = 4;

        /// <summary>
        /// Makes a shortcut that starts the app: KUDUBROWSE with "--app id", the app's picture, and the app's taskbar id
        /// (so a window started from it is grouped under it).
        /// </summary>
        public static void MakeShortcut(SiteApp app, string path, string iconPath)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(AppInfo.ExePath);
                link.SetArguments(app.Arguments);
                link.SetWorkingDirectory(Path.GetDirectoryName(AppInfo.ExePath) ?? string.Empty);
                link.SetIconLocation(iconPath, 0);
                link.SetDescription(Lang.T("Opens {0} in its own window", app.Name));
                var store = (IPropertyStore)link;
                Set(store, IdKey, app.TaskbarId);
                Check(store.Commit());
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ((IPersistFile)link).Save(path, true);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }

        /// <summary>What a shortcut runs (its arguments) and its taskbar id, or nulls when it can't be read.</summary>
        public static (string Arguments, string TaskbarId) ReadShortcut(string path)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(path, 0);
                var args = new StringBuilder(1024);
                link.GetArguments(args, args.Capacity);
                return (args.ToString(), Get((IPropertyStore)link, IdKey));
            }
            catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException)
            {
                return (null, null);
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }

        /// <summary>
        /// Marks a window as the app's: its own taskbar button, and pinning it starts the app with its name and picture.
        /// Null takes the marks off again (as Windows asks before the window closes).
        /// </summary>
        public static void MarkWindow(IntPtr hwnd, SiteApp app, string iconPath)
        {
            if (hwnd == IntPtr.Zero) return;
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return;
            try
            {
                if (app != null)
                {
                    Set(store, RelaunchCommandKey, "\"" + AppInfo.ExePath + "\" " + app.Arguments);
                    Set(store, RelaunchNameKey, app.Name);
                    if (iconPath != null && File.Exists(iconPath)) Set(store, RelaunchIconKey, iconPath + ",0");
                    Set(store, IdKey, app.TaskbarId);
                }
                else
                {
                    foreach (var key in new[] { IdKey, RelaunchCommandKey, RelaunchNameKey, RelaunchIconKey }) Set(store, key, null);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }

        /// <summary>A window's taskbar id, or null when it has none of its own.</summary>
        public static string WindowTaskbarId(IntPtr hwnd)
        {
            var iid = typeof(IPropertyStore).GUID;
            if (hwnd == IntPtr.Zero || SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return null;
            try { return Get(store, IdKey); }
            finally { Marshal.ReleaseComObject(store); }
        }

        /// <summary>Sets a text (or, for null, nothing) under one of the app model keys.</summary>
        private static void Set(IPropertyStore store, uint id, string text)
        {
            var key = new PropertyKey { FormatId = AppUserModel, PropertyId = id };
            var value = new PropVariant();
            if (text != null)
            {
                value.Type = 31; // VT_LPWSTR
                value.Pointer = Marshal.StringToCoTaskMemUni(text);
            }
            try { Check(store.SetValue(ref key, ref value)); }
            finally { PropVariantClear(ref value); }
        }

        /// <summary>Reads a text under one of the app model keys.</summary>
        private static string Get(IPropertyStore store, uint id)
        {
            var key = new PropertyKey { FormatId = AppUserModel, PropertyId = id };
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { return value.Type == 31 && value.Pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.Pointer) : null; }
            finally { PropVariantClear(ref value); }
        }

        private static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        // ---- Windows' interfaces ------------------------------------------------------------------------------------

        [DllImport("shell32.dll")]
        private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
        }

        /// <summary>A PROPVARIANT holding a text (24 bytes, as on 64-bit Windows).</summary>
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink
        {
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
            void GetIDList(out IntPtr idList);
            void SetIDList(IntPtr idList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
