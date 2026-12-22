using System;
using System.Runtime.InteropServices;

namespace SimuLean.Unity
{
    /// <summary>Picks a file to open at run time (the HUD's Data workspace). Null when there is none, or it was cancelled.</summary>
    public interface IFilePicker
    {
        /// <summary>Asks for a table file (CSV or Excel); returns its full path, or null.</summary>
        string PickTableFile(string title, string folder);
    }

    /// <summary>
    /// The runtime file pickers. On Windows (a player or the editor) the system's open dialog (comdlg32, no dependency;
    /// modal: the HUD waits meanwhile); elsewhere none, and the Data workspace's typed path is the way to give a file.
    /// Tests set <see cref="Current"/> so no dialog opens.
    /// </summary>
    public static class HudFilePicker
    {
        private static IFilePicker current;

        /// <summary>The picker the HUD uses (null = none on this platform: type the path).</summary>
        public static IFilePicker Current
        {
            get => current ?? (current = Default());
            set => current = value;
        }

        private static IFilePicker Default()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return new WindowsFilePicker();
#else
            return null;
#endif
        }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    /// <summary>The Windows open dialog (<c>GetOpenFileNameW</c>), filtered to CSV and Excel files.</summary>
    internal sealed class WindowsFilePicker : IFilePicker
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public string lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OpenFileName ofn);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        private const int FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 0x8, Explorer = 0x80000;
        private const int MaxPath = 4096;

        public string PickTableFile(string title, string folder)
        {
            IntPtr buffer = Marshal.AllocHGlobal(MaxPath * 2);
            try
            {
                Marshal.Copy(new byte[MaxPath * 2], 0, buffer, MaxPath * 2);
                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileName)),
                    hwndOwner = GetActiveWindow(),
                    // pairs of (label, pattern), each ended by \0, the list by a second \0
                    lpstrFilter = "Tables (*.csv, *.xlsx, *.xls)\0*.csv;*.xlsx;*.xls\0All files (*.*)\0*.*\0\0",
                    nFilterIndex = 1,
                    lpstrFile = buffer,
                    nMaxFile = MaxPath,
                    lpstrInitialDir = string.IsNullOrWhiteSpace(folder) ? null : folder,
                    lpstrTitle = title,
                    // NoChangeDir: the process's working folder (relative paths of the model) stays as it is
                    Flags = FileMustExist | PathMustExist | NoChangeDir | Explorer,
                };
                if (!GetOpenFileNameW(ref ofn)) return null;   // cancelled (or failed: the typed path remains)
                string path = Marshal.PtrToStringUni(buffer);
                return string.IsNullOrWhiteSpace(path) ? null : path;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }
#endif
}
