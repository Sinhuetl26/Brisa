using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Brisa
{
    internal static class Folders
    {
        const string DialogTitle = "Elegir carpeta de destino";
        const int Cancelled = unchecked((int)0x800704C7);
        const uint FOS_NOCHANGEDIR = 0x8, FOS_PICKFOLDERS = 0x20,
                   FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        public static string Downloads()
        {
            Guid downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr path = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(ref downloads, 0, IntPtr.Zero, out path) == 0 && path != IntPtr.Zero)
                    return Marshal.PtrToStringUni(path);
            }
            catch (EntryPointNotFoundException) { }
            finally { Marshal.FreeCoTaskMem(path); }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        public static string Choose(System.Windows.Window owner, string initialFolder)
        {
            IntPtr handle = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).EnsureHandle();
            if (!Directory.Exists(initialFolder)) initialFolder = Downloads();
            if (!Directory.Exists(initialFolder)) initialFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                return ChooseNative(handle, initialFolder);
            }
            catch (Exception)
            {
                // Distintos HRESULT de Shell se traducen en distintas excepciones de .NET.
                using (var picker = new Forms.FolderBrowserDialog())
                {
                    picker.Description = DialogTitle;
                    picker.SelectedPath = initialFolder;
                    return picker.ShowDialog(new DialogOwner(handle)) == Forms.DialogResult.OK
                        ? picker.SelectedPath : null;
                }
            }
        }

        static string ChooseNative(IntPtr handle, string initialFolder)
        {
            IFileOpenDialog dialog = (IFileOpenDialog)new FileOpenDialog();
            IShellItem initial = null, selected = null;
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FOS_NOCHANGEDIR | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                dialog.SetTitle(DialogTitle);
                Guid itemId = typeof(IShellItem).GUID;
                SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref itemId, out initial);
                dialog.SetFolder(initial);

                int hr = dialog.Show(handle);
                if (hr == Cancelled) return null;
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out selected);
                string path;
                selected.GetDisplayName(SIGDN_FILESYSPATH, out path);
                return path;
            }
            finally
            {
                if (selected != null) Marshal.ReleaseComObject(selected);
                if (initial != null) Marshal.ReleaseComObject(initial);
                Marshal.ReleaseComObject(dialog);
            }
        }

        sealed class DialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public DialogOwner(IntPtr handle) { Handle = handle; }
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog { }

        // Los miembros sin uso conservan el orden de la tabla de metodos COM.
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder();
            void SetFolder(IShellItem folder);
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel();
            void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string path);
        }
    }
}
