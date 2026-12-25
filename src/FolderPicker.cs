using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace FrameMark
{
    internal static class FolderPicker
    {
        const uint PickFolders = 0x20, ForceFileSystem = 0x40, PathMustExist = 0x800, NoChangeDir = 0x8;
        const uint FileSystemPath = 0x80058000;
        const int Cancelled = unchecked((int)0x800704C7);

        public static string Choose(Window owner, string title, string initial)
        {
            IntPtr handle = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).EnsureHandle();
            string folder = Directory.Exists(initial) ? Path.GetFullPath(initial) : null;
            try { return ChooseNative(handle, title, folder); }
            catch (COMException error) { if (error.ErrorCode == Cancelled) return null; }
            catch (InvalidCastException) { }
            catch (EntryPointNotFoundException) { }

            using (var dialog = new Forms.FolderBrowserDialog { Description = title, ShowNewFolderButton = true })
            {
                if (folder != null) dialog.SelectedPath = folder;
                return dialog.ShowDialog(new WindowOwner(handle)) == Forms.DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        static string ChooseNative(IntPtr owner, string title, string folder)
        {
            IFileOpenDialog dialog = null;
            IShellItem initial = null, selected = null;
            try
            {
                dialog = (IFileOpenDialog)new FileOpenDialog();
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | PickFolders | ForceFileSystem | PathMustExist | NoChangeDir);
                dialog.SetTitle(title);
                Guid itemId = typeof(IShellItem).GUID;
                if (folder != null && SHCreateItemFromParsingName(folder, IntPtr.Zero, ref itemId, out initial) == 0)
                    dialog.SetFolder(initial);

                int result = dialog.Show(owner);
                if (result == Cancelled) return null;
                Marshal.ThrowExceptionForHR(result);
                dialog.GetResult(out selected);
                string path;
                selected.GetDisplayName(FileSystemPath, out path);
                return path;
            }
            finally
            {
                if (selected != null) Marshal.ReleaseComObject(selected);
                if (initial != null) Marshal.ReleaseComObject(initial);
                if (dialog != null) Marshal.ReleaseComObject(dialog);
            }
        }

        sealed class WindowOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public WindowOwner(IntPtr handle) { Handle = handle; }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog { }

        // Keep COM methods in their native vtable order, including unused entries before GetResult.
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handlerId, ref Guid id, out IntPtr result);
            void GetParent(out IShellItem item);
            void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
