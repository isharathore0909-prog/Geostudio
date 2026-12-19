using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GeoStudio.PointCloud
{
    /// <summary>
    /// Lightweight wrapper around QGIS/OSGeo4W laszip3.dll for fast, zero-disk-temp
    /// random-seek LAZ decompression.
    /// </summary>
    internal sealed class LasZipReader : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipCreateFn(out IntPtr pointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipDestroyFn(IntPtr pointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipOpenReaderFn(
            IntPtr pointer,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
            out int isCompressed);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipCloseReaderFn(IntPtr pointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipSeekPointFn(IntPtr pointer, long index);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipReadPointFn(IntPtr pointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LaszipGetPointPointerFn(IntPtr pointer, out IntPtr point);

        private static readonly object InitLock = new();
        private static bool _initialized;
        private static IntPtr _dllHandle;
        private static LaszipCreateFn? _create;
        private static LaszipDestroyFn? _destroy;
        private static LaszipOpenReaderFn? _openReader;
        private static LaszipCloseReaderFn? _closeReader;
        private static LaszipSeekPointFn? _seekPoint;
        private static LaszipReadPointFn? _readPoint;
        private static LaszipGetPointPointerFn? _getPointPtr;

        private IntPtr _handle;
        private bool _opened;

        public static bool IsAvailable
        {
            get
            {
                EnsureLoaded();
                return _dllHandle != IntPtr.Zero && _create != null && _openReader != null && _seekPoint != null && _readPoint != null && _getPointPtr != null;
            }
        }

        private static void EnsureLoaded()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                _initialized = true;

                string? dllPath = FindLasZipDll();
                if (dllPath == null || !NativeLibrary.TryLoad(dllPath, out _dllHandle))
                    return;

                _create = GetExport<LaszipCreateFn>("laszip_create");
                _destroy = GetExport<LaszipDestroyFn>("laszip_destroy");
                _openReader = GetExport<LaszipOpenReaderFn>("laszip_open_reader");
                _closeReader = GetExport<LaszipCloseReaderFn>("laszip_close_reader");
                _seekPoint = GetExport<LaszipSeekPointFn>("laszip_seek_point");
                _readPoint = GetExport<LaszipReadPointFn>("laszip_read_point");
                _getPointPtr = GetExport<LaszipGetPointPointerFn>("laszip_get_point_pointer");
            }
        }

        private static T? GetExport<T>(string name) where T : Delegate
        {
            if (_dllHandle != IntPtr.Zero && NativeLibrary.TryGetExport(_dllHandle, name, out IntPtr addr))
                return Marshal.GetDelegateForFunctionPointer<T>(addr);
            return null;
        }

        private static string? FindLasZipDll()
        {
            string local = Path.Combine(AppContext.BaseDirectory, "laszip3.dll");
            if (File.Exists(local)) return local;

            var fixedCandidates = new[]
            {
                @"C:\Program Files\QGIS 3.40.14\bin\laszip3.dll",
                @"C:\Program Files\QGIS 3.38\bin\laszip3.dll",
                @"C:\Program Files\QGIS 3.36\bin\laszip3.dll",
                @"C:\Program Files\QGIS 3.34\bin\laszip3.dll",
                @"C:\Program Files\QGIS 3.28\bin\laszip3.dll"
            };
            foreach (var p in fixedCandidates)
                if (File.Exists(p)) return p;

            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (Directory.Exists(pf))
                {
                    foreach (var dir in Directory.GetDirectories(pf, "QGIS*"))
                    {
                        string p = Path.Combine(dir, "bin", "laszip3.dll");
                        if (File.Exists(p)) return p;
                    }
                }
            }
            catch { }

            return null;
        }

        public LasZipReader(string filePath)
        {
            EnsureLoaded();
            if (!IsAvailable)
                throw new NotSupportedException("laszip3.dll is not available.");

            if (_create!(out _handle) != 0 || _handle == IntPtr.Zero)
                throw new InvalidOperationException("laszip_create failed.");

            if (_openReader!(_handle, filePath, out _) != 0)
            {
                _destroy?.Invoke(_handle);
                _handle = IntPtr.Zero;
                throw new InvalidOperationException($"laszip_open_reader failed for '{filePath}'.");
            }
            _opened = true;
        }

        public IntPtr GetPointPointer()
        {
            if (_getPointPtr!(_handle, out IntPtr pt) != 0 || pt == IntPtr.Zero)
                throw new InvalidOperationException("laszip_get_point_pointer failed.");
            return pt;
        }

        public bool Seek(long index) => _seekPoint!(_handle, index) == 0;

        public bool ReadNext() => _readPoint!(_handle) == 0;

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                if (_opened)
                {
                    try { _closeReader?.Invoke(_handle); } catch { }
                    _opened = false;
                }
                try { _destroy?.Invoke(_handle); } catch { }
                _handle = IntPtr.Zero;
            }
        }
    }
}
